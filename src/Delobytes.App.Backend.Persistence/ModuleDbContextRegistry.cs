using Delobytes.App.Backend.Contracts.Modules;

namespace Delobytes.App.Backend.Persistence;

/// <summary>
/// Default <see cref="IModuleDbContextRegistry"/> implementation. Registration happens during
/// service composition and the list is read at startup, so the lock only guards against
/// concurrent reads for diagnostics.
/// </summary>
public sealed class ModuleDbContextRegistry : IModuleDbContextRegistry
{
    private readonly object _sync = new();
    private readonly List<ModuleDbContextDescriptor> _descriptors = new();
    private readonly HashSet<Type> _contextTypes = new();

    /// <inheritdoc/>
    public void Add(ModuleDbContextDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        lock (_sync)
        {
            if (_contextTypes.Add(descriptor.ContextType))
            {
                _descriptors.Add(descriptor);
            }
        }
    }

    /// <inheritdoc/>
    public IReadOnlyList<ModuleDbContextDescriptor> All
    {
        get
        {
            lock (_sync)
            {
                return _descriptors.ToArray();
            }
        }
    }
}
