namespace Delobytes.App.Backend.Integrations.Domain.Enums;

/// <summary>
/// Lifecycle status of a <see cref="Entities.Connection"/>.
/// </summary>
/// <remarks>
/// <c>Provisioning</c> covers the window between a validated connection and the Catalog.Channel row it
/// points at: Integrations mints the channel identifier itself, so that row appears asynchronously.
/// <c>Inactive</c> is a connection paused by the user, and <c>CredentialsRejected</c> is one the
/// channel stopped accepting: both keep the channel and its history, but only the paused one is
/// resumed with the stored key, while the rejected one needs a new key.
/// </remarks>
public enum ConnectionStatus
{
    Provisioning = 0,
    Active = 1,
    Inactive = 2,

    /// <summary>
    /// Provisioning gave up: the channel was never created. The stored credentials were discarded
    /// with the failed attempt, so the connection has to be set up again.
    /// </summary>
    Failed = 3,

    /// <summary>
    /// The channel rejected the stored credentials (an expired or revoked API key). The channel and
    /// its history stay, the key is kept until the user replaces it, and synchronization is stopped
    /// instead of being retried on schedule.
    /// </summary>
    CredentialsRejected = 4
}
