using Delobytes.App.Backend.Integrations.Application.SalesChannels;
using Delobytes.App.Backend.Integrations.Domain.Entities;

namespace Delobytes.App.Backend.Integrations.Application.Interfaces;

/// <summary>
/// Уведомляет об ошибках интеграции.
/// </summary>
public interface IIntegrationAlertNotifier
{
    /// <summary>
    /// Sends an operational alert when a connection stops because the channel rejected its credentials.
    /// Enqueues an alert for the tenant that owns the connection.
    /// </summary>
    /// <param name="connection">Connection that stopped.</param>
    /// <param name="failure">Why the credentials were rejected.</param>
    /// <param name="jobType">Job type that observed the rejection.</param>
    /// <param name="reason">Human-readable explanation, already safe to show to the user.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task NotifyConnectionStoppedAsync(
        Connection connection,
        ChannelAuthorizationFailure failure,
        string jobType,
        string reason,
        CancellationToken cancellationToken);
}
