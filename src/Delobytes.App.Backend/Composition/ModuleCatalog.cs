using System.Reflection;
using Delobytes.App.Backend.Contracts.Modules;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyModel;

namespace Delobytes.App.Backend.Composition;

internal enum ModuleDiscoverySource
{
    Convention,
    Configuration,
}

internal sealed record DiscoveredModule(IModule Module, ModuleDiscoverySource Source);

internal sealed record ModuleAssemblySource(string AssemblyName, ModuleDiscoverySource Source);

internal static class ModuleCatalog
{
    private const string ModuleAssemblyPrefix = "Delobytes.App.Backend.";
    private const string ModuleAssemblySuffix = ".Api";
    private const string AdditionalAssembliesKey = "Modules:Additional";
    private const string DisabledAssembliesKey = "Modules:Disabled";

    public static IReadOnlyList<DiscoveredModule> Discover(IConfiguration configuration)
    {
        string[] conventionalAssemblyNames = (DependencyContext.Default?.RuntimeLibraries ?? Array.Empty<RuntimeLibrary>())
            .Select(library => library.Name)
            .Where(IsModuleAssemblyName)
            .ToArray();

        IReadOnlyList<ModuleAssemblySource> sources = ResolveAssemblies(conventionalAssemblyNames, configuration);
        List<DiscoveredModule> discovered = new();

        foreach (ModuleAssemblySource source in sources)
        {
            Assembly assembly = LoadAssembly(source);
            foreach (Type type in LoadableTypes(assembly))
            {
                if (!type.IsPublic
                    || type.IsNested
                    || !typeof(IModule).IsAssignableFrom(type)
                    || type is { IsAbstract: true } or { IsInterface: true })
                {
                    continue;
                }

                IModule module = (IModule)Activator.CreateInstance(type)!;
                discovered.Add(new DiscoveredModule(module, source.Source));
            }
        }

        if (discovered.Count == 0)
        {
            // Starting without modules would serve 404 for every business route with no error at all.
            throw new InvalidOperationException(
                "No IModule implementations were found. Check that the module *.Api assemblies are referenced by the host.");
        }

        Validate(discovered.Select(item => item.Module).ToArray());
        IReadOnlyList<IModule> ordered = OrderModules(discovered.Select(item => item.Module).ToArray());
        Dictionary<IModule, DiscoveredModule> byModule = discovered.ToDictionary(item => item.Module);
        return ordered.Select(module => byModule[module]).ToArray();
    }

    public static IReadOnlyList<ModuleAssemblySource> ResolveAssemblies(
        IEnumerable<string> conventionalAssemblyNames,
        IConfiguration configuration)
    {
        HashSet<string> disabled = new(ReadStringArray(configuration, DisabledAssembliesKey), StringComparer.OrdinalIgnoreCase);
        List<ModuleAssemblySource> sources = new();
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

        foreach (string name in conventionalAssemblyNames)
        {
            if (!disabled.Contains(name) && seen.Add(name))
            {
                sources.Add(new ModuleAssemblySource(name, ModuleDiscoverySource.Convention));
            }
        }

        foreach (string name in ReadStringArray(configuration, AdditionalAssembliesKey))
        {
            if (!disabled.Contains(name) && seen.Add(name))
            {
                sources.Add(new ModuleAssemblySource(name, ModuleDiscoverySource.Configuration));
            }
        }

        return sources;
    }

    public static IReadOnlyList<IModule> ValidateAndOrder(IReadOnlyList<IModule> modules)
    {
        Validate(modules);
        return OrderModules(modules);
    }

    private static void Validate(IReadOnlyList<IModule> modules)
    {
        Dictionary<string, IModule> byId = new(StringComparer.Ordinal);
        foreach (IModule module in modules)
        {
            if (!byId.TryAdd(module.ModuleId, module))
            {
                throw new InvalidOperationException(
                    $"Duplicate module id '{module.ModuleId}': modules '{byId[module.ModuleId].GetType().FullName}' and '{module.GetType().FullName}' declare the same ModuleId.");
            }
        }

        foreach (IModule module in modules)
        {
            if (module.MinCoreApiVersion > CoreApiVersion.Current)
            {
                throw new InvalidOperationException(
                    $"Module '{module.ModuleId}' requires core API version {module.MinCoreApiVersion}, but the host provides {CoreApiVersion.Current}.");
            }

            foreach (string dependency in module.Dependencies)
            {
                if (!byId.ContainsKey(dependency))
                {
                    throw new InvalidOperationException(
                        $"Module '{module.ModuleId}' depends on unknown module '{dependency}'.");
                }
            }
        }

        DetectCycles(modules, byId);
    }

    private static void DetectCycles(IReadOnlyList<IModule> modules, Dictionary<string, IModule> byId)
    {
        Dictionary<string, int> state = new(StringComparer.Ordinal);
        List<string> path = new();

        foreach (IModule module in modules.OrderBy(item => item.ModuleId, StringComparer.Ordinal))
        {
            Visit(module.ModuleId);
        }

        void Visit(string moduleId)
        {
            if (state.TryGetValue(moduleId, out int current))
            {
                if (current == 1)
                {
                    int start = path.IndexOf(moduleId);
                    List<string> cycle = path.GetRange(start, path.Count - start);
                    cycle.Add(moduleId);
                    throw new InvalidOperationException(
                        $"Module dependency cycle detected: {string.Join(" -> ", cycle)}.");
                }

                return;
            }

            state[moduleId] = 1;
            path.Add(moduleId);

            foreach (string dependency in byId[moduleId].Dependencies)
            {
                Visit(dependency);
            }

            path.RemoveAt(path.Count - 1);
            state[moduleId] = 2;
        }
    }

    private static IReadOnlyList<IModule> OrderModules(IReadOnlyList<IModule> modules)
    {
        List<IModule> remaining = modules
            .OrderBy(module => module.Name, StringComparer.Ordinal)
            .ThenBy(module => module.ModuleId, StringComparer.Ordinal)
            .ToList();
        List<IModule> ordered = new(modules.Count);
        HashSet<string> registered = new(StringComparer.Ordinal);

        while (remaining.Count > 0)
        {
            IModule? next = remaining.FirstOrDefault(module => module.Dependencies.All(registered.Contains));
            if (next is null)
            {
                throw new InvalidOperationException(
                    $"Module dependency cycle detected among: {string.Join(", ", remaining.Select(module => module.ModuleId))}.");
            }

            ordered.Add(next);
            registered.Add(next.ModuleId);
            remaining.Remove(next);
        }

        return ordered;
    }

    private static string[] ReadStringArray(IConfiguration configuration, string key)
    {
        string[]? values = configuration.GetSection(key).Get<string[]>();
        return values is null
            ? Array.Empty<string>()
            : values.Where(value => !string.IsNullOrWhiteSpace(value)).Select(value => value.Trim()).ToArray();
    }

    private static Assembly LoadAssembly(ModuleAssemblySource source)
    {
        try
        {
            return Assembly.Load(new AssemblyName(source.AssemblyName));
        }
        catch (Exception ex) when (ex is FileNotFoundException or FileLoadException or BadImageFormatException)
        {
            string origin = source.Source == ModuleDiscoverySource.Configuration
                ? $"listed in '{AdditionalAssembliesKey}'"
                : "discovered by convention";
            throw new InvalidOperationException(
                $"Failed to load module assembly '{source.AssemblyName}' ({origin}): {ex.Message}",
                ex);
        }
    }

    private static bool IsModuleAssemblyName(string name) =>
        name.StartsWith(ModuleAssemblyPrefix, StringComparison.Ordinal)
        && name.EndsWith(ModuleAssemblySuffix, StringComparison.Ordinal);

    private static IEnumerable<Type> LoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.Where(type => type is not null)!;
        }
    }
}
