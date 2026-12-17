using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Application.Models;
using Delobytes.App.Backend.Integrations.Contracts.Events;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Delobytes.App.Backend.Integrations.Infrastructure.BackgroundServices;

/// <summary>
/// Repairs connections stuck in <c>Provisioning</c>.
/// </summary>
/// <remarks>
/// There is no transactional outbox in this solution: the provisioning event is published after
/// SaveChanges, so a crash in between, a broker outage or a consumer that gave up leaves a connection
/// whose channel never appears. The table is the source of truth, so the fix is to re-derive the
/// event from it: every stale row is republished, and a row that stays stale is failed after
/// <see cref="FailAfter"/> so the card returns to "Не подключено" instead of spinning forever.
/// Both consumers are idempotent, therefore republishing is safe.
/// </remarks>
public sealed class ConnectionProvisioningReconciler : BackgroundService
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan RepublishAfter = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan FailAfter = TimeSpan.FromMinutes(10);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ConnectionProvisioningReconciler> _logger;
    private readonly TimeProvider _timeProvider;

    public ConnectionProvisioningReconciler(
        IServiceScopeFactory scopeFactory,
        ILogger<ConnectionProvisioningReconciler> logger,
        TimeProvider timeProvider)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        _timeProvider = timeProvider;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using PeriodicTimer timer = new PeriodicTimer(TickInterval);

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await SweepAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Provisioning reconciler sweep failed; retrying on the next tick.");
            }
        }
    }

    /// <summary>
    /// Runs one repair pass. Internal for tests: the timer loop above only schedules it.
    /// </summary>
    internal async Task SweepAsync(CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();

        IConnectionRepository repository = scope.ServiceProvider.GetRequiredService<IConnectionRepository>();
        IEventPublisher publisher = scope.ServiceProvider.GetRequiredService<IEventPublisher>();
        ITenantContextSetter tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContextSetter>();

        DateTimeOffset now = _timeProvider.GetUtcNow();

        List<StaleProvisioningConnection> stale = await repository
            .GetStaleProvisioningAsync(now - RepublishAfter, cancellationToken);

        foreach (StaleProvisioningConnection item in stale)
        {
            // The query bypasses the tenant filter, so every row is processed under its own tenant:
            // the publish filter takes the header from here and the write guard compares against it.
            tenantContext.SetTenantId(item.TenantId);

            try
            {
                if (now - item.Connection.CreatedAt > FailAfter)
                {
                    item.Connection.Status = ConnectionStatus.Failed;
                    // No channel exists, so nobody can use this key: do not keep a credential for a
                    // dead record.
                    item.Connection.ApiKey = string.Empty;
                    item.Connection.UpdatedAt = now;

                    await repository.SaveChangesAsync(cancellationToken);

                    _logger.LogWarning(
                        "Connection {ConnectionId} for template {TemplateCode} could not be provisioned " +
                        "within {FailAfter}; marked as Failed.",
                        item.Connection.Id,
                        item.TemplateCode,
                        FailAfter);

                    continue;
                }

                await publisher.PublishAsync(
                    new ConnectionProvisioningStartedEvent
                    {
                        ConnectionId = item.Connection.Id,
                        ChannelId = item.Connection.ChannelId,
                        SystemChannelTemplateId = item.Connection.SystemChannelTemplateId,
                        TemplateCode = item.TemplateCode,
                        ChannelName = item.Connection.Name,
                    },
                    cancellationToken);

                // Marks the republish so the next sweep waits another interval instead of flooding
                // the queue with the same request every tick.
                item.Connection.UpdatedAt = now;
                await repository.SaveChangesAsync(cancellationToken);

                _logger.LogInformation(
                    "Republished provisioning for connection {ConnectionId} (channel {ChannelId}).",
                    item.Connection.Id,
                    item.Connection.ChannelId);
            }
            finally
            {
                tenantContext.Clear();
            }
        }
    }
}
