using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Finance.Application.Aggregation;
using Delobytes.App.Backend.Finance.Application.Interfaces;
using Delobytes.App.Backend.Finance.Application.Models;
using Delobytes.App.Backend.Finance.Infrastructure.Aggregation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Delobytes.App.Backend.Finance.Infrastructure.BackgroundServices;

/// <summary>
/// Drains the aggregate rebuild queue and performs the one-time initial backfill for tenants whose
/// daily aggregates have never been built. Every tenant runs in its own scope because aggregate
/// writes are tenant-scoped and one failing tenant must not stop the others.
/// </summary>
public class PnlAggregateRebuildHostedService : BackgroundService
{
    private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(30);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly PnlAggregateRebuildQueue _queue;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<PnlAggregateRebuildHostedService> _logger;

    /// <param name="scopeFactory">Scope factory used to create one tenant scope per task.</param>
    /// <param name="queue">Queue of rebuild tasks.</param>
    /// <param name="timeProvider">Clock source.</param>
    /// <param name="logger">Logger instance.</param>
    public PnlAggregateRebuildHostedService(
        IServiceScopeFactory scopeFactory,
        PnlAggregateRebuildQueue queue,
        TimeProvider timeProvider,
        ILogger<PnlAggregateRebuildHostedService> logger)
    {
        _scopeFactory = scopeFactory;
        _queue = queue;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(StartupDelay, _timeProvider, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        try
        {
            await RunInitialBackfillAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Initial P&L aggregate backfill failed.");
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                IReadOnlyList<PnlAggregateRebuildRange> tasks = await _queue.DequeueAllAsync(stoppingToken);

                foreach (PnlAggregateRebuildRange task in tasks)
                {
                    await ProcessRangeAsync(task.TenantId, task.From, task.To, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "P&L aggregate rebuild pass failed.");
            }
        }
    }

    private async Task RunInitialBackfillAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<PnlAggregateRebuildRange> targets;

        using (IServiceScope lookupScope = _scopeFactory.CreateScope())
        {
            IPnlAggregateStore store = lookupScope.ServiceProvider.GetRequiredService<IPnlAggregateStore>();
            targets = await store.LoadTenantsMissingAggregatesAsync(cancellationToken);
        }

        if (targets.Count == 0)
        {
            return;
        }

        _logger.LogInformation(
            "Initial P&L aggregate backfill covers {TenantCount} tenant(s).",
            targets.Count);

        foreach (PnlAggregateRebuildRange target in targets)
        {
            try
            {
                await ProcessRangeAsync(target.TenantId, target.From, target.To, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Initial P&L aggregate backfill failed for tenant {TenantId}.",
                    target.TenantId);
            }
        }
    }

    private async Task ProcessRangeAsync(
        Guid tenantId,
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken)
    {
        try
        {
            using IServiceScope scope = _scopeFactory.CreateScope();
            scope.ServiceProvider.GetRequiredService<ITenantContextSetter>().SetTenantId(tenantId);

            PnlAggregateRebuilder rebuilder = scope.ServiceProvider.GetRequiredService<PnlAggregateRebuilder>();
            await rebuilder.RebuildAsync(from, to, cancellationToken);

            _logger.LogInformation(
                "Rebuilt P&L daily aggregates. TenantId={TenantId}, From={From}, To={To}",
                tenantId,
                from,
                to);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "P&L aggregate rebuild failed. TenantId={TenantId}, From={From}, To={To}",
                tenantId,
                from,
                to);
        }
    }
}
