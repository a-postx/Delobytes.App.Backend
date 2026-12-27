using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Contracts.Tenancy;
using Delobytes.App.Backend.Integrations.Application.Events;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Application.Jobs;
using Delobytes.App.Backend.Integrations.Application.Options;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Delobytes.App.Backend.Integrations.Infrastructure.BackgroundServices;

/// <summary>
/// Ticks on a fixed interval and, for every active tenant, dispatches as many Pending
/// <see cref="JobRun"/> rows as fit within the tenant's plan parallelism entitlement. Dispatch means publishing the internal
/// event that triggers the corresponding orchestration handler (ProductsImportOrchestrator,
/// OrdersImportOrchestrator); the orchestrator itself transitions the JobRun to Running.
/// </summary>
public class WorkerHostedService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly BackgroundJobsOptions _options;
    private readonly ILogger<WorkerHostedService> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly IChannelJobTypeRegistry _jobTypes;

    public WorkerHostedService(
        IServiceScopeFactory scopeFactory,
        IOptions<BackgroundJobsOptions> options,
        ILogger<WorkerHostedService> logger,
        TimeProvider timeProvider,
        IChannelJobTypeRegistry jobTypes)
    {
        _scopeFactory = scopeFactory;
        _options = options.Value;
        _logger = logger;
        _timeProvider = timeProvider;
        _jobTypes = jobTypes;
    }

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using PeriodicTimer timer = new PeriodicTimer(TimeSpan.FromSeconds(_options.WorkerTickIntervalSeconds));

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await TickAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "WorkerHostedService: tick failed.");
            }
        }
    }

    internal async Task TickAsync(CancellationToken cancellationToken)
    {
        Guid? cursor = null;

        while (true)
        {
            List<Guid> tenantIds = await GetTenantPageAsync(cursor, cancellationToken);

            foreach (Guid tenantId in tenantIds)
            {
                try
                {
                    await ProcessTenantAsync(tenantId, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "WorkerHostedService: failed to dispatch pending jobs for tenant {TenantId}.", tenantId);
                }
            }

            if (tenantIds.Count < _options.TenantPageSize)
            {
                break;
            }

            cursor = tenantIds[tenantIds.Count - 1];
        }
    }

    private async Task<List<Guid>> GetTenantPageAsync(Guid? cursor, CancellationToken cancellationToken)
    {
        // Scope живёт одну страницу: тик не должен держать DbContext Identity всё время обхода.
        using IServiceScope lookupScope = _scopeFactory.CreateScope();

        ITenantDirectory tenantDirectory = lookupScope.ServiceProvider.GetRequiredService<ITenantDirectory>();

        return await tenantDirectory.GetActiveTenantIdsAsync(cursor, _options.TenantPageSize, cancellationToken);
    }

    private async Task ProcessTenantAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        using IServiceScope scope = _scopeFactory.CreateScope();

        ITenantContextSetter tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContextSetter>();
        tenantContext.SetTenantId(tenantId);

        try
        {
            IJobRunRepository jobRunRepository = scope.ServiceProvider.GetRequiredService<IJobRunRepository>();
            ITenantEntitlementsProvider entitlementsProvider =
                scope.ServiceProvider.GetRequiredService<ITenantEntitlementsProvider>();
            IEventPublisher eventPublisher = scope.ServiceProvider.GetRequiredService<IEventPublisher>();
            ICorrelationScope correlationScope = scope.ServiceProvider.GetRequiredService<ICorrelationScope>();

            TenantEntitlements entitlements = await entitlementsProvider.GetAsync(cancellationToken);

            if (!entitlements.HasServiceAccess)
            {
                _logger.LogDebug(
                    "WorkerHostedService: tenant {TenantId} subscription status {Status} has no service access, skipping.",
                    tenantId,
                    entitlements.Status);
                return;
            }

            int parallelism = entitlements.MaxBackgroundJobsParallelism;

            if (parallelism <= 0)
            {
                return;
            }

            int runningCount = await jobRunRepository.CountRunningJobsAsync(tenantId, cancellationToken);
            int availableSlots = parallelism - runningCount;

            if (availableSlots <= 0)
            {
                return;
            }

            DateTimeOffset now = _timeProvider.GetUtcNow();

            List<JobRun> pendingJobs = await jobRunRepository.GetPendingJobsAsync(tenantId, availableSlots, now, cancellationToken);

            foreach (JobRun jobRun in pendingJobs)
            {
                await DispatchAsync(jobRun, eventPublisher, correlationScope, cancellationToken);
            }
        }
        finally
        {
            tenantContext.Clear();
        }
    }

    private async Task DispatchAsync(
        JobRun jobRun,
        IEventPublisher eventPublisher,
        ICorrelationScope correlationScope,
        CancellationToken cancellationToken)
    {
        using (correlationScope.BeginNew())
        {
            ChannelJobKind? kind = _jobTypes.ResolveKind(jobRun.JobType);

            switch (kind)
            {
                case ChannelJobKind.ProductsImport:
                    await eventPublisher.PublishAsync(
                        new ProductsImportRequestedEvent { JobRunId = jobRun.Id, ConnectionId = jobRun.ConnectionId },
                        cancellationToken);
                    break;

                case ChannelJobKind.FinanceImport:
                    await eventPublisher.PublishAsync(
                        new FinanceEntriesImportRequestedEvent { JobRunId = jobRun.Id, ConnectionId = jobRun.ConnectionId },
                        cancellationToken);
                    break;

                case ChannelJobKind.OrdersImport:
                    // One event type for every orders import flavour: the consumer reads the job
                    // type (and therefore the channel fetchers) from the JobRun itself.
                    await eventPublisher.PublishAsync(
                        new OrdersImportRequestedEvent { JobRunId = jobRun.Id, ConnectionId = jobRun.ConnectionId },
                        cancellationToken);
                    break;

                default:
                    _logger.LogWarning(
                        "WorkerHostedService: JobRun {JobRunId} has unsupported JobType {JobType}, cannot dispatch.",
                        jobRun.Id,
                        jobRun.JobType);
                    return;
            }

            _logger.LogInformation(
                "WorkerHostedService: dispatched JobRun {JobRunId} ({JobType}) for connection {ConnectionId}.",
                jobRun.Id,
                jobRun.JobType,
                jobRun.ConnectionId);
        }
    }
}
