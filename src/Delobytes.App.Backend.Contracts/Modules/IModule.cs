using System.Reflection;
using Microsoft.Extensions.DependencyInjection;

namespace Delobytes.App.Backend.Contracts.Modules;

/// <summary>
/// A bounded context registered with the host. Implementations are discovered by scanning the
/// module <c>*.Api</c> assemblies and the assemblies listed in <c>Modules:Additional</c>, so
/// adding a module does not require editing the host composition.
/// </summary>
public interface IModule
{
    /// <summary>
    /// Stable identifier used in dependencies and diagnostics. Must be unique across the application.
    /// </summary>
    public string ModuleId { get; }

    /// <summary>
    /// Display name used for logging and deterministic registration order.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Informational module version, taken from the module assembly.
    /// </summary>
    public Version Version { get; }

    /// <summary>
    /// Minimum <see cref="CoreApiVersion.Current"/> the module needs to run.
    /// </summary>
    public int MinCoreApiVersion { get; }

    /// <summary>
    /// <see cref="ModuleId"/> values that must be registered before this module.
    /// </summary>
    public IReadOnlyList<string> Dependencies { get; }

    /// <summary>
    /// Assembly that contains the module handlers, validators and requests.
    /// </summary>
    public Assembly HandlerAssembly { get; }

    /// <summary>
    /// Registers the module presentation layer: controllers, request validators and Swagger comments.
    /// </summary>
    /// <param name="services">Service collection.</param>
    public void AddApi(IServiceCollection services);

    /// <summary>
    /// Registers the module persistence, messaging and integration services.
    /// </summary>
    /// <param name="services">Service collection.</param>
    /// <param name="context">Configuration and secrets supplied by the host.</param>
    public void AddInfrastructure(IServiceCollection services, ModuleContext context);
}
