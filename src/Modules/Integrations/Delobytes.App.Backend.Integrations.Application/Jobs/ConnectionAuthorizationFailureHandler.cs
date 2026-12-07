using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Application.SalesChannels;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace Delobytes.App.Backend.Integrations.Application.Jobs;

/// <summary>
/// Reacts to a credential rejection by a channel. A confirmed terminal rejection (an expired key
/// reported twice in a row, or one report of a revoked key) moves the connection to
/// <see cref="ConnectionStatus.CredentialsRejected"/>, which makes the scheduler skip its schedules
/// and stops the hourly retry loop, and alerts the tenant. A partial rejection (a missing method
/// role) leaves the connection running, because its other job types may still work.
/// </summary>
public sealed class ConnectionAuthorizationFailureHandler
{
    /// <summary>
    /// How many rejections in a row an expired key needs before the connection is stopped.
    /// </summary>
    /// <remarks>
    /// A channel can report an expiry that is not one — Ozon has answered "Api-key has expired" on
    /// keys that kept working — so the first answer only fails the run and the next scheduled one
    /// gives the channel a chance to behave. A revoked or deactivated key is conclusive on its own:
    /// it does not come back without a new key.
    /// </remarks>
    private const int ExpiredRejectionsBeforeStop = 2;

    private readonly IConnectionRepository _connections;
    private readonly IIntegrationAlertNotifier _alerts;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ConnectionAuthorizationFailureHandler> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="ConnectionAuthorizationFailureHandler"/> class.
    /// </summary>
    /// <param name="connections">Connection repository.</param>
    /// <param name="alerts">Operational alert notifier.</param>
    /// <param name="timeProvider">Clock source.</param>
    /// <param name="logger">Logger instance.</param>
    public ConnectionAuthorizationFailureHandler(
        IConnectionRepository connections,
        IIntegrationAlertNotifier alerts,
        TimeProvider timeProvider,
        ILogger<ConnectionAuthorizationFailureHandler> logger)
    {
        _connections = connections;
        _alerts = alerts;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>
    /// Records the rejection and stops the connection once it is confirmed. Idempotent: a connection
    /// that is already not active is left untouched, so several job types observing the same
    /// rejection produce one transition and one alert.
    /// </summary>
    /// <param name="connection">Connection whose credentials were rejected.</param>
    /// <param name="exception">Rejection as reported by the channel client.</param>
    /// <param name="jobType">Job type that observed the rejection.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task HandleAsync(
        Connection connection,
        ChannelAuthorizationException exception,
        string jobType,
        CancellationToken cancellationToken)
    {
        if (!exception.IsTerminal)
        {
            return;
        }

        if (connection.Status != ConnectionStatus.Active)
        {
            return;
        }

        int rejections = connection.ConsecutiveCredentialRejections + 1;
        bool confirmed = exception.Failure != ChannelAuthorizationFailure.Expired
            || rejections >= ExpiredRejectionsBeforeStop;

        connection.ConsecutiveCredentialRejections = rejections;
        connection.UpdatedAt = _timeProvider.GetUtcNow();

        if (!confirmed)
        {
            await _connections.SaveChangesAsync(cancellationToken);

            _logger.LogWarning(
                "Connection {ConnectionId}: channel rejected the key as expired ({StatusCode}) while running {JobType}; "
                + "retrying on the next schedule before stopping ({Rejections}/{Threshold}).",
                connection.Id,
                exception.StatusCode,
                jobType,
                rejections,
                ExpiredRejectionsBeforeStop);

            return;
        }

        connection.Status = ConnectionStatus.CredentialsRejected;

        await _connections.SaveChangesAsync(cancellationToken);

        _logger.LogWarning(
            "Connection {ConnectionId} stopped: channel authorization failed ({Failure}, HTTP {StatusCode}) while running {JobType}.",
            connection.Id,
            exception.Failure,
            exception.StatusCode,
            jobType);

        try
        {
            await _alerts.NotifyConnectionStoppedAsync(
                connection,
                exception.Failure,
                jobType,
                exception.Message,
                cancellationToken);
        }
        catch (Exception ex)
        {
            // The connection is already stopped: failing the alert must not turn the job outcome into
            // a retry, and the run's own error already carries the reason.
            _logger.LogError(
                ex,
                "Failed to enqueue the stopped-connection alert for connection {ConnectionId}.",
                connection.Id);
        }
    }
}
