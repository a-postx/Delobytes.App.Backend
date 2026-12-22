using System.Reflection;
using Microsoft.Extensions.DependencyInjection;

namespace Delobytes.App.Backend.Contracts.Modules;

/// <summary>
/// Base module implementation that supplies the metadata derived from the module type and
/// defaults every module would otherwise repeat. A module only declares its identity and
/// service registrations.
/// </summary>
public abstract class ModuleBase : IModule
{
    /// <inheritdoc/>
    public virtual string ModuleId => Name;

    /// <inheritdoc/>
    public abstract string Name { get; }

    /// <inheritdoc/>
    public virtual Version Version => GetType().Assembly.GetName().Version ?? new Version(0, 0, 0, 0);

    /// <inheritdoc/>
    public virtual int MinCoreApiVersion => CoreApiVersion.Current;

    /// <inheritdoc/>
    public virtual IReadOnlyList<string> Dependencies => Array.Empty<string>();

    /// <inheritdoc/>
    public abstract Assembly HandlerAssembly { get; }

    /// <inheritdoc/>
    public abstract void AddApi(IServiceCollection services);

    /// <inheritdoc/>
    public abstract void AddInfrastructure(IServiceCollection services, ModuleContext context);
}
