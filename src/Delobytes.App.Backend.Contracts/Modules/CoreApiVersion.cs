namespace Delobytes.App.Backend.Contracts.Modules;

/// <summary>
/// Version of the module contract implemented by the host. A module declares the minimum it
/// requires in <see cref="IModule.MinCoreApiVersion"/>.
/// </summary>
public static class CoreApiVersion
{
    /// <summary>
    /// Current module contract version.
    /// </summary>
    public const int Current = 1;
}
