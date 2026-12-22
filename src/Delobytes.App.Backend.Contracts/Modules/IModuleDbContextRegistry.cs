namespace Delobytes.App.Backend.Contracts.Modules;

/// <summary>
/// Ordered list of module DbContexts the host migrates on startup. Registration order follows
/// module registration order.
/// </summary>
public interface IModuleDbContextRegistry
{
    /// <summary>
    /// Adds a context descriptor. Idempotent by <see cref="ModuleDbContextDescriptor.ContextType"/>.
    /// </summary>
    /// <param name="descriptor">Descriptor to add.</param>
    public void Add(ModuleDbContextDescriptor descriptor);

    /// <summary>
    /// Gets all registered descriptors in registration order.
    /// </summary>
    public IReadOnlyList<ModuleDbContextDescriptor> All { get; }
}
