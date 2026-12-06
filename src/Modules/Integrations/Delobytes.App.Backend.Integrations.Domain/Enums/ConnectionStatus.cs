namespace Delobytes.App.Backend.Integrations.Domain.Enums;

/// <summary>
/// Lifecycle status of a <see cref="Entities.Connection"/>.
/// </summary>
/// <remarks>
/// <c>Provisioning</c> covers the window between a validated connection and the Catalog.Channel row it
/// points at: Integrations mints the channel identifier itself, so that row appears asynchronously.
/// <c>Inactive</c> is both "paused by the user" and "credentials no longer accepted": marketplace keys
/// expire on their own, so a stale connection naturally ends up there and needs no separate state.
/// </remarks>
public enum ConnectionStatus
{
    Provisioning = 0,
    Active = 1,
    Inactive = 2,
    Failed = 3
}
