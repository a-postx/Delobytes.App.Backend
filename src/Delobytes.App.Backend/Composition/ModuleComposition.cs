using Delobytes.App.Backend.Application.Behaviours;
using Delobytes.App.Backend.Contracts.Modules;
using Microsoft.AspNetCore.Mvc;
using Serilog;

namespace Delobytes.App.Backend.Composition;

internal static class ModuleComposition
{
    // Module assemblies are discovered from the application dependency graph, the same way ASP.NET
    // Core finds controllers, plus explicitly configured assemblies. Adding a module therefore
    // means adding a project reference (or Modules:Additional entry), not editing the host.
    public static WebApplicationBuilder AddModules(this WebApplicationBuilder builder)
    {
        IReadOnlyList<DiscoveredModule> discovered = ModuleCatalog.Discover(builder.Configuration);
        IReadOnlyList<IModule> modules = discovered.Select(item => item.Module).ToArray();
        ModuleContext context = new(builder.Configuration, builder.Configuration.GetRequiredAppSecrets());

        foreach (DiscoveredModule item in discovered)
        {
            string source = item.Source == ModuleDiscoverySource.Convention ? "convention" : "configuration";
            Log.Information(
                "Module {ModuleId}: version {Version}, MinCoreApiVersion {MinCoreApiVersion}, discovered by {DiscoverySource}",
                item.Module.ModuleId,
                item.Module.Version,
                item.Module.MinCoreApiVersion,
                source);
        }

        // Controllers live in the module assemblies, so their parts are registered explicitly
        // instead of relying on MVC guessing the application assembly from the entry point.
        IMvcBuilder mvc = builder.Services.AddControllers();

        foreach (IModule module in modules)
        {
            mvc.AddApplicationPart(module.GetType().Assembly);

            module.AddApi(builder.Services);
            module.AddInfrastructure(builder.Services, context);
        }

        builder.Services.AddMediatR(cfg =>
        {
            foreach (IModule module in modules)
            {
                cfg.RegisterServicesFromAssembly(module.HandlerAssembly);
            }

            // Authorization behaviour must run before validation behaviour.
            cfg.AddOpenBehavior(typeof(AuthorizationBehaviour<,>));
            cfg.AddOpenBehavior(typeof(ValidationBehaviour<,>));
        });

        // Exposed for diagnostics and for the composition test that pins the module set.
        builder.Services.AddSingleton(modules);

        return builder;
    }
}
