using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Application.SalesChannels;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace Delobytes.App.Backend.Integrations.Application.Jobs;

/// <summary>
/// Reacts to a credential rejection by a channel. A terminal rejection (expired or invalid key)
/// moves the connection to <see cref="ConnectionStatus.CredentialsRejected"/>, which makes the scheduler skip its
/// schedules and stops the hourly retry loop, and alerts the tenant. A partial rejection (a missing
/// method role) leaves the connection running, because its other job types may still work.
/// </summary>
public sealed class ConnectionAuthorizationFailureHandler
{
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
    /// Stops the connection when the rejection is terminal. Idempotent: a connection that is already
    /// not active is left untouched, so several job types observing the same rejection produce one
    /// transition and one alert.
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

        connection.Status = ConnectionStatus.CredentialsRejected;
        connection.UpdatedAt = _timeProvider.GetUtcNow();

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
