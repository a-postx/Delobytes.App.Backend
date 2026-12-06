namespace Delobytes.App.Backend.Catalog.Contracts.Events;

/// <summary>
/// Published by Catalog once the channel row exists (or was already there).
/// </summary>
/// <remarks>
/// Integrations uses it to activate the connection and to start synchronization schedules. Catalog
/// publishes it on every request, including the redelivered ones, so a lost confirmation heals when
/// the reconciler republishes the provisioning request.
/// </remarks>
public record ChannelProvisionedEvent
{
    /// <summary>Identifier of the channel that now exists.</summary>
    public Guid ChannelId { get; init; }
}
