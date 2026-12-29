using Delobytes.App.Backend.Contracts.Accounting;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Application.Jobs;
using Delobytes.App.Backend.Integrations.Application.Options;
using Delobytes.App.Backend.Integrations.Application.SalesChannels;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NCrontab;

namespace Delobytes.App.Backend.Integrations.Infrastructure.BackgroundServices;

/// <summary>
/// Producer side of the background job pipeline: ticks on a fixed interval and, for every due
/// <see cref="JobSchedule"/> across every tenant, materialises the occurrence as a Pending
/// <see cref="JobRun"/> and advances the schedule. It does not check active runs, tenant
/// parallelism or rate-limit slots: the queue is durable and <see cref="WorkerHostedService"/>
/// decides when a Pending run may start. Each due occurrence is queued as-is (overlap policy
/// "queue"); a schedule only fires once per NextRunAt because the tick advances it.
/// </summary>
public class SchedulerHostedService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly BackgroundJobsOptions _options;
    private readonly ILogger<SchedulerHostedService> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly IChannelJobTypeRegistry _jobTypes;

    public SchedulerHostedService(
        IServiceScopeFactory scopeFactory,
        IOptions<BackgroundJobsOptions> options,
        ILogger<SchedulerHostedService> logger,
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
        using PeriodicTimer timer = new PeriodicTimer(TimeSpan.FromSeconds(_options.SchedulerTickIntervalSeconds));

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
                _logger.LogError(ex, "SchedulerHostedService: tick failed.");
            }
        }
    }

    internal async Task TickAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        List<JobSchedule> dueSchedules;

        using (IServiceScope lookupScope = _scopeFactory.CreateScope())
        {
            IJobScheduleRepository scheduleRepository = lookupScope.ServiceProvider.GetRequiredService<IJobScheduleRepository>();
            dueSchedules = await scheduleRepository.GetDueSchedulesAsync(now, cancellationToken);
        }

        if (dueSchedules.Count == 0)
        {
            return;
        }

        _logger.LogInformation("SchedulerHostedService: {Count} schedule(s) due.", dueSchedules.Count);

        foreach (JobSchedule schedule in dueSchedules)
        {
            try
            {
                await ProcessScheduleAsync(schedule, now, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "SchedulerHostedService: failed to process schedule {ScheduleId} (tenant {TenantId}, connection {ConnectionId}).",
                    schedule.Id,
                    schedule.TenantId,
                    schedule.ConnectionId);
            }
        }
    }

    // One scope per schedule: schedules in the same tick can belong to different tenants, and
    // every tenant-scoped repository resolved inside must see the matching ambient TenantId.
    private async Task ProcessScheduleAsync(JobSchedule schedule, DateTimeOffset now, CancellationToken cancellationToken)
    {
        using IServiceScope scope = _scopeFactory.CreateScope();

        ITenantContextSetter tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContextSetter>();
        tenantContext.SetTenantId(schedule.TenantId);

        try
        {
            IConnectionRepository connectionRepository = scope.ServiceProvider.GetRequiredService<IConnectionRepository>();
            IJobScheduleRepository scheduleRepository = scope.ServiceProvider.GetRequiredService<IJobScheduleRepository>();
            ITenantSettingsProvider tenantSettingsProvider = scope.ServiceProvider.GetRequiredService<ITenantSettingsProvider>();
            JobRunStarter jobRunStarter = scope.ServiceProvider.GetRequiredService<JobRunStarter>();

            Connection? connection = await connectionRepository.FindByIdWithTemplateAsync(schedule.ConnectionId, cancellationToken);

            if (connection == null || !connection.IsActive)
            {
                _logger.LogWarning(
                    "SchedulerHostedService: connection {ConnectionId} for schedule {ScheduleId} is missing or inactive, skipping this tick.",
                    schedule.ConnectionId,
                    schedule.Id);

                await AdvanceScheduleAsync(schedule, now, scheduleRepository, tenantSettingsProvider, cancellationToken);
                return;
            }

            string? channelCode = connection.SystemChannelTemplate?.Code;

            // A schedule left over from a previous channel mapping (e.g. an OrdersImport schedule
            // on an Ozon connection) would make every tick create a job the consumer cannot run.
            if (_jobTypes.ResolveKind(schedule.JobType) is ChannelJobKind.OrdersImport or ChannelJobKind.FinanceImport
                && !_jobTypes.IsServedByChannel(channelCode, schedule.JobType))
            {
                // NextRunAt is deliberately not advanced: the schedule stays visible as due, so an
                // operator (or the seeder, which disables it) sees that it is wrong.
                _logger.LogDebug(
                    "SchedulerHostedService: schedule {ScheduleId} skipped, job type {JobType} does not " +
                    "belong to connection {ConnectionId} of channel '{ChannelCode}'.",
                    schedule.Id,
                    schedule.JobType,
                    schedule.ConnectionId,
                    channelCode);
                return;
            }

            JobRun jobRun = await jobRunStarter.CreatePendingAsync(
                schedule.ConnectionId,
                schedule.JobType,
                requestedByUserId: null,
                cancellationToken);

            _logger.LogInformation(
                "SchedulerHostedService: queued JobRun {JobRunId} ({JobType}) for connection {ConnectionId} from schedule {ScheduleId}.",
                jobRun.Id,
                schedule.JobType,
                schedule.ConnectionId,
                schedule.Id);

            await AdvanceScheduleAsync(schedule, now, scheduleRepository, tenantSettingsProvider, cancellationToken);
        }
        finally
        {
            tenantContext.Clear();
        }
    }

    private async Task AdvanceScheduleAsync(
        JobSchedule schedule,
        DateTimeOffset now,
        IJobScheduleRepository scheduleRepository,
        ITenantSettingsProvider tenantSettingsProvider,
        CancellationToken cancellationToken)
    {
        TimeZoneInfo timeZone = await ResolveTenantTimeZoneAsync(tenantSettingsProvider, schedule.TenantId, cancellationToken);

        schedule.LastRunAt = now;
        schedule.NextRunAt = ComputeNextRunAt(schedule.CronExpression, timeZone, now);

        await scheduleRepository.UpdateAsync(schedule, cancellationToken);
    }

    private async Task<TimeZoneInfo> ResolveTenantTimeZoneAsync(
        ITenantSettingsProvider tenantSettingsProvider,
        Guid tenantId,
        CancellationToken cancellationToken)
    {
        try
        {
            TenantAccountingSettings settings = await tenantSettingsProvider.GetAccountingSettingsAsync(cancellationToken);
            return TenantTimeZones.Resolve(settings.TimeZoneId);
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            _logger.LogWarning(
                ex,
                "SchedulerHostedService: could not resolve time zone for tenant {TenantId}, falling back to UTC.",
                tenantId);
            return TimeZoneInfo.Utc;
        }
    }

    private static DateTimeOffset ComputeNextRunAt(string cronExpression, TimeZoneInfo timeZone, DateTimeOffset fromUtc)
    {
        CrontabSchedule parsedSchedule = CrontabSchedule.Parse(cronExpression);
        DateTime fromLocal = TimeZoneInfo.ConvertTime(fromUtc, timeZone).DateTime;
        DateTime nextLocal = parsedSchedule.GetNextOccurrence(fromLocal);
        DateTime nextLocalUnspecified = DateTime.SpecifyKind(nextLocal, DateTimeKind.Unspecified);
        DateTime nextUtc = TimeZoneInfo.ConvertTimeToUtc(nextLocalUnspecified, timeZone);
        return new DateTimeOffset(nextUtc, TimeSpan.Zero);
    }
}
