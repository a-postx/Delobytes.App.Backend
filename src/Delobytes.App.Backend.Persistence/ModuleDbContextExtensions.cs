using Delobytes.App.Backend.Contracts.Modules;
using Delobytes.App.Backend.Persistence.Interceptors;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Delobytes.App.Backend.Persistence;

/// <summary>
/// Registers a module DbContext with the persistence services every module shares:
/// the audit interceptor and the <see cref="TimeProvider"/> it depends on, and a descriptor in
/// <see cref="IModuleDbContextRegistry"/> so the host migrates the context without knowing the
/// module type.
/// </summary>
public static class ModuleDbContextExtensions
{
    private const string RootNamespace = "Delobytes.App.Backend.";

    /// <summary>
    /// Adds a module DbContext configured by <paramref name="configure"/>, with the shared
    /// audit interceptor attached.
    /// </summary>
    /// <typeparam name="TContext">Module DbContext type.</typeparam>
    /// <param name="services">Service collection.</param>
    /// <param name="configure">Provider and module-specific options; called for every context instance.</param>
    /// <param name="moduleName">
    /// Module name used in migration logs. When omitted, the module segment of the context
    /// namespace after <c>Delobytes.App.Backend.</c> is used.
    /// </param>
    /// <returns>The same <see cref="IServiceCollection"/> for chaining.</returns>
    public static IServiceCollection AddModuleDbContext<TContext>(
        this IServiceCollection services,
        Action<IServiceProvider, DbContextOptionsBuilder> configure,
        string? moduleName = null)
        where TContext : DbContext
    {
        services.TryAddSingleton(TimeProvider.System);

        // Scoped: the interceptor depends on the scoped IUserContext, and EF Core resolves
        // interceptors from the provider that owns the DbContext — the same scope.
        services.TryAddScoped<AuditableEntityInterceptor>();

        services.AddDbContext<TContext>((serviceProvider, options) =>
        {
            configure(serviceProvider, options);
            options.AddInterceptors(serviceProvider.GetRequiredService<AuditableEntityInterceptor>());
        });

        IModuleDbContextRegistry registry = GetOrAddRegistry(services);
        registry.Add(new ModuleDbContextDescriptor(
            typeof(TContext),
            moduleName ?? DeriveModuleName(typeof(TContext))));

        return services;
    }

    private static IModuleDbContextRegistry GetOrAddRegistry(IServiceCollection services)
    {
        if (services.LastOrDefault(descriptor => descriptor.ServiceType == typeof(IModuleDbContextRegistry))
            ?.ImplementationInstance is IModuleDbContextRegistry existing)
        {
            return existing;
        }

        ModuleDbContextRegistry registry = new();
        services.AddSingleton<IModuleDbContextRegistry>(registry);
        return registry;
    }

    private static string DeriveModuleName(Type contextType)
    {
        string? ns = contextType.Namespace;
        if (!string.IsNullOrEmpty(ns) && ns.StartsWith(RootNamespace, StringComparison.Ordinal))
        {
            string remainder = ns.Substring(RootNamespace.Length);
            int separator = remainder.IndexOf('.', StringComparison.Ordinal);
            return separator >= 0 ? remainder.Substring(0, separator) : remainder;
        }

        return contextType.Name;
    }
}
