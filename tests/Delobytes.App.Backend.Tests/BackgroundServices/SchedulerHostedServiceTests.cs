using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.BackgroundServices;
using Delobytes.App.Backend.Contracts.Accounting;
using Delobytes.App.Backend.Integrations.Application.Extensions;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Application.Jobs;
using Delobytes.App.Backend.Integrations.Application.Models;
using Delobytes.App.Backend.Integrations.Application.Options;
using Delobytes.App.Backend.Integrations.Application.SalesChannels;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Domain.Enums;
using Delobytes.App.Backend.Integrations.Infrastructure.SalesChannels;
using Delobytes.App.Backend.Services;
using Delobytes.Testing;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Tests.BackgroundServices;

/// <summary>
/// Tests SchedulerHostedService: per tick it must turn each due JobSchedule into a Pending
/// JobRun, respect the one-active-job-per-connection/type rule, and advance the schedule's
/// NextRunAt in the tenant's time zone. It publishes nothing itself — dispatch, and therefore
/// the parallelism limit, is the worker's job.
/// </summary>
[Collection("BackgroundServices")]
public partial class SchedulerHostedServiceTests
{
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _connectionId = Guid.NewGuid();
    private readonly Mock<IJobScheduleRepository> _scheduleRepositoryMock = new Mock<IJobScheduleRepository>();
    private readonly Mock<IJobRunRepository> _jobRunRepositoryMock = new Mock<IJobRunRepository>();
    private readonly Mock<IConnectionRepository> _connectionRepositoryMock = new Mock<IConnectionRepository>();
    private readonly Mock<ITenantSettingsProvider> _tenantSettingsProviderMock = new Mock<ITenantSettingsProvider>();
    private readonly MessageTenantContext _tenantContext = new MessageTenantContext();

    public SchedulerHostedServiceTests()
    {
        _connectionRepositoryMock
            .Setup(r => r.FindByIdWithTemplateAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildConnection());

        _tenantSettingsProviderMock
            .Setup(p => p.GetAccountingSettingsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TenantAccountingSettings { Currency = "RUB", TimeZoneId = "UTC" });

        // The scheduler now refuses to create a JobRun once the tenant's parallelism limit is
        // reached; these tests exercise the tick itself, so give every tenant room to run.
        _tenantSettingsProviderMock
            .Setup(p => p.GetMaxBackgroundJobsParallelismAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(4);

        _jobRunRepositoryMock
            .Setup(r => r.CountRunningJobsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(0);

        _jobRunRepositoryMock
            .Setup(r => r.HasActiveJobAsync(It.IsAny<Guid>(), It.IsAny<JobType>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        // Ozon FBO/FBS schedules are gated by the cross-type check instead of HasActiveJobAsync.
        _jobRunRepositoryMock
            .Setup(r => r.HasActiveOzonOrdersJobAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        _jobRunRepositoryMock
            .Setup(r => r.CreateAsync(It.IsAny<JobRun>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((JobRun jobRun, CancellationToken _) => jobRun);

        _scheduleRepositoryMock
            .Setup(r => r.GetDueSchedulesAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<JobSchedule>());

        _scheduleRepositoryMock
            .Setup(r => r.UpdateAsync(It.IsAny<JobSchedule>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
    }

    // ── Tick: job creation ──────────────────────────────────────────────────────────

    [Fact]
    public async Task Tick_WhenNoSchedulesAreDue_CreatesNoJobRuns()
    {
        SchedulerHostedService scheduler = BuildScheduler();

        await RunSingleTickAsync(scheduler);

        _jobRunRepositoryMock.Verify(
            r => r.CreateAsync(It.IsAny<JobRun>(), It.IsAny<CancellationToken>()),
            Times.Never);
        _scheduleRepositoryMock.Verify(
            r => r.UpdateAsync(It.IsAny<JobSchedule>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Tick_DueOrdersImportSchedule_CreatesPendingSystemJobRunAndTypeSpecificRow()
    {
        // Arrange
        JobSchedule schedule = BuildSchedule(JobType.WbOrdersImport);
        SetupDueSchedules(schedule);

        List<JobRun> createdRuns = new List<JobRun>();
        _jobRunRepositoryMock
            .Setup(r => r.CreateAsync(It.IsAny<JobRun>(), It.IsAny<CancellationToken>()))
            .Callback((JobRun jobRun, CancellationToken _) => createdRuns.Add(jobRun))
            .ReturnsAsync((JobRun jobRun, CancellationToken _) => jobRun);

        SchedulerHostedService scheduler = BuildScheduler();

        // Act
        await RunSingleTickAsync(scheduler);

        // Assert
        createdRuns.Should().HaveCount(1);
        JobRun created = createdRuns[0];
        created.ConnectionId.Should().Be(_connectionId);
        created.JobType.Should().Be(JobType.WbOrdersImport);
        created.Status.Should().Be(JobStatus.Pending);
        created.RequestedByUserId.Should().BeNull("scheduler-initiated jobs are system-owned");
        created.CreatedAt.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));

        _jobRunRepositoryMock.Verify(
            r => r.CreateProductsImportJobAsync(It.IsAny<ProductsImportJob>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Tick_DueProductsImportSchedule_CreatesProductsTypeSpecificRow()
    {
        JobSchedule schedule = BuildSchedule(JobType.ProductsImport);
        SetupDueSchedules(schedule);

        SchedulerHostedService scheduler = BuildScheduler();

        await RunSingleTickAsync(scheduler);

        _jobRunRepositoryMock.Verify(
            r => r.CreateProductsImportJobAsync(
                It.Is<ProductsImportJob>(j => j.JobRunId != Guid.Empty),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Tick_UnsupportedJobType_CreatesJobRunWithoutTypeSpecificRow()
    {
        // No scheduler case handles an undefined job type; the JobRun must still exist so the work
        // is tracked rather than silently dropped.
        JobSchedule schedule = BuildSchedule((JobType)99);
        SetupDueSchedules(schedule);

        SchedulerHostedService scheduler = BuildScheduler();

        await RunSingleTickAsync(scheduler);

        _jobRunRepositoryMock.Verify(
            r => r.CreateAsync(It.IsAny<JobRun>(), It.IsAny<CancellationToken>()),
            Times.Once);
        _jobRunRepositoryMock.Verify(
            r => r.CreateProductsImportJobAsync(It.IsAny<ProductsImportJob>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    // ── Tick: channel → orders job type mapping ────────────────────────────────────────

    [Fact]
    public async Task Tick_OzonConnection_CreatesOrdersImportFboJobRun_NeverOrdersImport()
    {
        _connectionRepositoryMock
            .Setup(r => r.FindByIdWithTemplateAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildConnection(ChannelCatalog.OzonCode));

        JobSchedule schedule = BuildSchedule(JobType.OzonOrdersImportFbo);
        SetupDueSchedules(schedule);

        List<JobRun> createdRuns = new List<JobRun>();
        _jobRunRepositoryMock
            .Setup(r => r.CreateAsync(It.IsAny<JobRun>(), It.IsAny<CancellationToken>()))
            .Callback((JobRun jobRun, CancellationToken _) => createdRuns.Add(jobRun))
            .ReturnsAsync((JobRun jobRun, CancellationToken _) => jobRun);

        SchedulerHostedService scheduler = BuildScheduler();

        await RunSingleTickAsync(scheduler);

        createdRuns.Should().HaveCount(1);
        createdRuns[0].JobType.Should().Be(JobType.OzonOrdersImportFbo);
        createdRuns.Should().NotContain(r => r.JobType == JobType.WbOrdersImport);
    }

    [Fact]
    public async Task Tick_WildberriesConnection_StillCreatesOrdersImportJobRun()
    {
        _connectionRepositoryMock
            .Setup(r => r.FindByIdWithTemplateAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildConnection(ChannelCatalog.WildberriesCode));

        JobSchedule schedule = BuildSchedule(JobType.WbOrdersImport);
        SetupDueSchedules(schedule);

        List<JobRun> createdRuns = new List<JobRun>();
        _jobRunRepositoryMock
            .Setup(r => r.CreateAsync(It.IsAny<JobRun>(), It.IsAny<CancellationToken>()))
            .Callback((JobRun jobRun, CancellationToken _) => createdRuns.Add(jobRun))
            .ReturnsAsync((JobRun jobRun, CancellationToken _) => jobRun);

        SchedulerHostedService scheduler = BuildScheduler();

        await RunSingleTickAsync(scheduler);

        createdRuns.Should().ContainSingle(r => r.JobType == JobType.WbOrdersImport);
    }

    [Fact]
    public async Task Tick_UnknownChannelConnection_OrdersScheduleProducesNoJobRunAndDoesNotAdvance()
    {
        // A channel that serves no orders job type must never get an orders job, and the
        // schedule is left due (not advanced) so a stale/misconfigured mapping stays visible.
        _connectionRepositoryMock
            .Setup(r => r.FindByIdWithTemplateAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildConnection("yandex.kit"));

        JobSchedule schedule = BuildSchedule(JobType.WbOrdersImport);
        SetupDueSchedules(schedule);

        DateTimeOffset? nextRunAtBeforeTick = schedule.NextRunAt;
        SchedulerHostedService scheduler = BuildScheduler();

        await RunSingleTickAsync(scheduler);

        _jobRunRepositoryMock.Verify(
            r => r.CreateAsync(It.IsAny<JobRun>(), It.IsAny<CancellationToken>()),
            Times.Never);
        _scheduleRepositoryMock.Verify(
            r => r.UpdateAsync(It.IsAny<JobSchedule>(), It.IsAny<CancellationToken>()),
            Times.Never);
        schedule.NextRunAt.Should().Be(nextRunAtBeforeTick);
    }

    // ── Tick: rate limiter pre-check ────────────────────────────────────────────────────

    [Theory]
    [InlineData(ChannelCatalog.WildberriesCode, JobType.WbOrdersImport)]
    [InlineData(ChannelCatalog.OzonCode, JobType.OzonOrdersImportFbo)]
    public async Task Tick_RateLimiterRefusesSlot_SkipsScheduleAndDoesNotAdvanceNextRunAt(
        string channelCode, JobType jobType)
    {
        _connectionRepositoryMock
            .Setup(r => r.FindByIdWithTemplateAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildConnection(channelCode));

        JobSchedule schedule = BuildSchedule(jobType);
        SetupDueSchedules(schedule);

        DateTimeOffset? nextRunAtBeforeTick = schedule.NextRunAt;
        Mock<IChannelRateLimiter> refusingLimiter = BuildOrdersRateLimiter(DateTimeOffset.UtcNow.AddMinutes(5));
        SchedulerHostedService scheduler = BuildScheduler(ordersRateLimiter: refusingLimiter.Object);

        await RunSingleTickAsync(scheduler);

        _jobRunRepositoryMock.Verify(
            r => r.CreateAsync(It.IsAny<JobRun>(), It.IsAny<CancellationToken>()),
            Times.Never);
        _scheduleRepositoryMock.Verify(
            r => r.UpdateAsync(It.IsAny<JobSchedule>(), It.IsAny<CancellationToken>()),
            Times.Never);
        schedule.NextRunAt.Should().Be(nextRunAtBeforeTick, "NextRunAt must stay untouched when the limiter refuses the slot");
    }

    // ── Tick: one active job per (ConnectionId, JobType) ──────────────────────────────

    [Fact]
    public async Task Tick_WhenActiveJobExists_SkipsScheduleAndDoesNotAdvanceNextRunAt()
    {
        // The skipped schedule must stay due so the next tick re-evaluates it once the
        // in-flight job frees the slot.
        JobSchedule schedule = BuildSchedule(JobType.WbOrdersImport);
        SetupDueSchedules(schedule);

        _jobRunRepositoryMock
            .Setup(r => r.HasActiveJobAsync(_connectionId, JobType.WbOrdersImport, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        DateTimeOffset? nextRunAtBeforeTick = schedule.NextRunAt;
        SchedulerHostedService scheduler = BuildScheduler();

        await RunSingleTickAsync(scheduler);

        _jobRunRepositoryMock.Verify(
            r => r.CreateAsync(It.IsAny<JobRun>(), It.IsAny<CancellationToken>()),
            Times.Never);
        _scheduleRepositoryMock.Verify(
            r => r.UpdateAsync(It.IsAny<JobSchedule>(), It.IsAny<CancellationToken>()),
            Times.Never);
        schedule.NextRunAt.Should().Be(nextRunAtBeforeTick, "a skipped tick must leave the schedule due");
        schedule.LastRunAt.Should().BeNull();
    }

    // ── Tick: connection guards ─────────────────────────────────────────────────────

    [Fact]
    public async Task Tick_WhenConnectionIsInactive_SkipsJobRunButAdvancesSchedule()
    {
        // Advancing anyway keeps an inactive connection from wedging the scheduler on
        // every subsequent tick.
        Connection inactive = BuildConnection();
        inactive.Status = ConnectionStatus.Inactive;

        _connectionRepositoryMock
            .Setup(r => r.FindByIdWithTemplateAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(inactive);

        JobSchedule schedule = BuildSchedule(JobType.WbOrdersImport);
        SetupDueSchedules(schedule);

        SchedulerHostedService scheduler = BuildScheduler();

        await RunSingleTickAsync(scheduler);

        _jobRunRepositoryMock.Verify(
            r => r.CreateAsync(It.IsAny<JobRun>(), It.IsAny<CancellationToken>()),
            Times.Never);
        _scheduleRepositoryMock.Verify(
            r => r.UpdateAsync(It.IsAny<JobSchedule>(), It.IsAny<CancellationToken>()),
            Times.Once);
        schedule.NextRunAt.Should().NotBeNull();
    }

    [Fact]
    public async Task Tick_WhenConnectionIsMissing_SkipsJobRunButAdvancesSchedule()
    {
        _connectionRepositoryMock
            .Setup(r => r.FindByIdWithTemplateAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Connection?)null);

        JobSchedule schedule = BuildSchedule(JobType.WbOrdersImport);
        SetupDueSchedules(schedule);

        SchedulerHostedService scheduler = BuildScheduler();

        await RunSingleTickAsync(scheduler);

        _jobRunRepositoryMock.Verify(
            r => r.CreateAsync(It.IsAny<JobRun>(), It.IsAny<CancellationToken>()),
            Times.Never);
        _scheduleRepositoryMock.Verify(
            r => r.UpdateAsync(It.IsAny<JobSchedule>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    // ── Tick: schedule advancement ──────────────────────────────────────────────────

    [Fact]
    public async Task Tick_AfterCreatingJobRun_AdvancesLastRunAtAndNextRunAt()
    {
        JobSchedule schedule = BuildSchedule(JobType.WbOrdersImport);
        SetupDueSchedules(schedule);

        DateTimeOffset tickStartedAt = DateTimeOffset.UtcNow;
        SchedulerHostedService scheduler = BuildScheduler();

        await RunSingleTickAsync(scheduler);

        schedule.LastRunAt.Should().NotBeNull();
        schedule.LastRunAt!.Value.Should().BeOnOrAfter(tickStartedAt.AddSeconds(-1));

        // "0 * * * *": the next boundary is within the coming hour of LastRunAt.
        schedule.NextRunAt.Should().NotBeNull();
        schedule.NextRunAt!.Value.Should().BeAfter(schedule.LastRunAt!.Value);
        schedule.NextRunAt!.Value.Should().BeBefore(schedule.LastRunAt!.Value.AddHours(1).AddMinutes(1));

        _scheduleRepositoryMock.Verify(
            r => r.UpdateAsync(schedule, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Theory]
    [InlineData("UTC")]
    [InlineData("Europe/Moscow")]
    [InlineData("Asia/Vladivostok")]
    public async Task Tick_AdvancesNextRunAt_ToTheNextHourlyBoundaryInTheTenantTimeZone(string timeZoneId)
    {
        _tenantSettingsProviderMock
            .Setup(p => p.GetAccountingSettingsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TenantAccountingSettings { Currency = "RUB", TimeZoneId = timeZoneId });

        JobSchedule schedule = BuildSchedule(JobType.WbOrdersImport);
        SetupDueSchedules(schedule);

        SchedulerHostedService scheduler = BuildScheduler();

        // Boundaries are sampled on both sides of the tick: if the test happens to straddle an
        // exact hour, the service may legitimately land on either one.
        TimeZoneInfo timeZone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        DateTimeOffset before = NextHourlyBoundary(timeZone, DateTimeOffset.UtcNow);

        await RunSingleTickAsync(scheduler);

        DateTimeOffset after = NextHourlyBoundary(timeZone, DateTimeOffset.UtcNow);

        _tenantSettingsProviderMock.Verify(
            p => p.GetAccountingSettingsAsync(_tenantId, It.IsAny<CancellationToken>()),
            Times.Once);

        schedule.NextRunAt.Should().NotBeNull();
        schedule.NextRunAt!.Value.Should().BeOneOf(new[] { before, after });
        schedule.NextRunAt.Value.Offset.Should().Be(TimeSpan.Zero, "NextRunAt is persisted in UTC");
    }

    [Fact]
    public async Task Tick_WhenTenantTimeZoneIsUnknown_FallsBackToUtcInsteadOfFailing()
    {
        _tenantSettingsProviderMock
            .Setup(p => p.GetAccountingSettingsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TenantAccountingSettings { Currency = "RUB", TimeZoneId = "Not/AZone" });

        JobSchedule schedule = BuildSchedule(JobType.WbOrdersImport);
        SetupDueSchedules(schedule);

        SchedulerHostedService scheduler = BuildScheduler();

        await RunSingleTickAsync(scheduler);

        // An unknown zone must not abort the tick: the schedule is still created and saved.
        schedule.NextRunAt.Should().NotBeNull();
        schedule.NextRunAt!.Value.Should().BeCloseTo(NextHourlyBoundary(TimeZoneInfo.Utc, DateTimeOffset.UtcNow), TimeSpan.FromMinutes(1));
        _scheduleRepositoryMock.Verify(
            r => r.UpdateAsync(schedule, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Tick_WhenTenantSettingsLookupThrows_FallsBackToUtc()
    {
        _tenantSettingsProviderMock
            .Setup(p => p.GetAccountingSettingsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("tenant not found"));

        JobSchedule schedule = BuildSchedule(JobType.WbOrdersImport);
        SetupDueSchedules(schedule);

        SchedulerHostedService scheduler = BuildScheduler();

        await RunSingleTickAsync(scheduler);

        schedule.NextRunAt.Should().NotBeNull();
    }

    // ── Tick: fault isolation and tenant fan-out ────────────────────────────────────

    [Fact]
    public async Task Tick_OneScheduleFails_DoesNotPreventTheNextOneFromBeingProcessed()
    {
        JobSchedule failing = BuildSchedule(JobType.WbOrdersImport);
        JobSchedule succeeding = BuildSchedule(JobType.WbOrdersImport);
        SetupDueSchedules(failing, succeeding);

        _jobRunRepositoryMock
            .SetupSequence(r => r.CreateAsync(It.IsAny<JobRun>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("db unavailable"))
            .ReturnsAsync(new JobRun());

        SchedulerHostedService scheduler = BuildScheduler();

        await RunSingleTickAsync(scheduler);

        _scheduleRepositoryMock.Verify(
            r => r.UpdateAsync(succeeding, It.IsAny<CancellationToken>()),
            Times.Once);

        // The failed schedule keeps its NextRunAt so it is retried on the next tick.
        failing.NextRunAt.Should().NotBeNull();
        failing.LastRunAt.Should().BeNull();
    }

    [Fact]
    public async Task Tick_DueSchedulesForDifferentTenants_CreatesAJobRunForEach()
    {
        Guid otherTenantId = Guid.NewGuid();
        Guid otherConnectionId = Guid.NewGuid();

        JobSchedule first = BuildSchedule(JobType.WbOrdersImport);
        JobSchedule second = BuildSchedule(JobType.WbOrdersImport);
        second.TenantId = otherTenantId;
        second.ConnectionId = otherConnectionId;

        // Each schedule carries its own TenantId because the scheduler resolves a fresh
        // per-schedule scope before touching any tenant-scoped repository.
        SetupDueSchedules(first, second);

        SchedulerHostedService scheduler = BuildScheduler();

        await RunSingleTickAsync(scheduler);

        _jobRunRepositoryMock.Verify(
            r => r.CreateAsync(It.IsAny<JobRun>(), It.IsAny<CancellationToken>()),
            Times.Exactly(2));
        _jobRunRepositoryMock.Verify(
            r => r.CreateAsync(
                It.Is<JobRun>(j => j.ConnectionId == otherConnectionId),
                It.IsAny<CancellationToken>()),
            Times.Once);

        // The tenant must be switched per schedule, not left at the first one's value:
        // the time zone lookup is keyed on the tenant and happens once per schedule.
        _tenantSettingsProviderMock.Verify(
            p => p.GetAccountingSettingsAsync(_tenantId, It.IsAny<CancellationToken>()),
            Times.Once);
        _tenantSettingsProviderMock.Verify(
            p => p.GetAccountingSettingsAsync(otherTenantId, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ExecuteAsync_WhenATickThrows_KeepsTicking()
    {
        // The loop must survive a failing tick; otherwise one bad query silently kills
        // scheduling for the lifetime of the pod.
        _scheduleRepositoryMock
            .SetupSequence(r => r.GetDueSchedulesAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("db unavailable"))
            .ReturnsAsync(new List<JobSchedule> { BuildSchedule(JobType.WbOrdersImport) });

        SchedulerHostedService scheduler = BuildScheduler(tickIntervalSeconds: 1);

        await scheduler.StartAsync(CancellationToken.None);

        await Wait.UntilAsync(
            () => _jobRunRepositoryMock.Invocations.Any(i => i.Method.Name == nameof(IJobRunRepository.CreateAsync)),
            TimeSpan.FromSeconds(20));

        await scheduler.StopAsync(CancellationToken.None);

        _jobRunRepositoryMock.Verify(
            r => r.CreateAsync(It.IsAny<JobRun>(), It.IsAny<CancellationToken>()),
            Times.AtLeastOnce);
    }

    // ── Helpers ─────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task ExecuteAsync_WhenStoppedDuringTick_DoesNotLogError()
    {
        // SIGTERM cancels the tick's DB call. That is a normal stop, not a failure: logging it at
        // error level makes every rollout look like a crash.
        TaskCompletionSource entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        _scheduleRepositoryMock
            .Setup(r => r.GetDueSchedulesAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Returns<DateTimeOffset, CancellationToken>(async (_, cancellationToken) =>
            {
                entered.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                return new List<JobSchedule>();
            });

        Mock<ILogger<SchedulerHostedService>> logger = new Mock<ILogger<SchedulerHostedService>>();
        SchedulerHostedService scheduler = BuildScheduler(tickIntervalSeconds: 1, logger: logger.Object);

        await scheduler.StartAsync(CancellationToken.None);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(20));
        await scheduler.StopAsync(CancellationToken.None);

        logger.Verify(
            l => l.Log(
                LogLevel.Error,
                It.IsAny<EventId>(),
                It.IsAny<It.IsAnyType>(),
                It.IsAny<Exception?>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Never);
    }

    private SchedulerHostedService BuildScheduler(
        int tickIntervalSeconds = 3600,
        IChannelRateLimiter? ordersRateLimiter = null,
        ILogger<SchedulerHostedService>? logger = null)
    {
        ServiceCollection services = new ServiceCollection();
        services.AddSingleton(_scheduleRepositoryMock.Object);
        services.AddSingleton(_jobRunRepositoryMock.Object);
        services.AddSingleton(_connectionRepositoryMock.Object);
        services.AddSingleton(_tenantSettingsProviderMock.Object);
        services.AddSingleton(_tenantContext);
        services.AddSingleton<JobRunStarter>(new JobRunStarter(
            _jobRunRepositoryMock.Object,
            TimeProvider.System,
            NullLogger<JobRunStarter>.Instance));

        IChannelRateLimiter limiter = ordersRateLimiter ?? BuildOrdersRateLimiter().Object;
        services.AddKeyedSingleton<IChannelRateLimiter>(ChannelCatalog.WildberriesCode, limiter);
        services.AddKeyedSingleton<IChannelRateLimiter>(ChannelCatalog.OzonCode, limiter);

        ServiceProvider provider = services.BuildServiceProvider();

        return new SchedulerHostedService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            Microsoft.Extensions.Options.Options.Create(new BackgroundJobsOptions { SchedulerTickIntervalSeconds = tickIntervalSeconds }),
            logger ?? NullLogger<SchedulerHostedService>.Instance,
            TimeProvider.System,
            new ChannelJobTypeRegistry(new ChannelModule[] { new WildberriesChannelModule(), new OzonChannelModule() }));
    }

    /// <summary>
    /// Limiter double that never refuses the tick: the scheduler only asks for the next allowed
    /// instant, and a refusal would silently change what these tests assert.
    /// </summary>
    private static Mock<IChannelRateLimiter> BuildOrdersRateLimiter(DateTimeOffset? nextAllowedAt = null)
    {
        Mock<IChannelRateLimiter> limiter = new Mock<IChannelRateLimiter>();
        limiter
            .Setup(l => l.GetNextRequestAllowedAtAsync(It.IsAny<RateLimitScope>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(nextAllowedAt);

        return limiter;
    }

    private void SetupDueSchedules(params JobSchedule[] schedules)
    {
        _scheduleRepositoryMock
            .Setup(r => r.GetDueSchedulesAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(schedules.ToList());
    }

    private JobSchedule BuildSchedule(JobType jobType)
    {
        return new JobSchedule
        {
            Id = Guid.NewGuid(),
            TenantId = _tenantId,
            ConnectionId = _connectionId,
            JobType = jobType,
            CronExpression = "0 * * * *",
            IsEnabled = true,
            LastRunAt = null,
            NextRunAt = DateTimeOffset.UtcNow.AddMinutes(-1),
        };
    }

    private Connection BuildConnection(string channelCode = ChannelCatalog.WildberriesCode)
    {
        Guid templateId = Guid.NewGuid();

        return new Connection
        {
            Id = _connectionId,
            ChannelId = Guid.NewGuid(),
            SystemChannelTemplateId = templateId,
            Name = "Test connection",
            ApiKey = "test-key",
            Status = ConnectionStatus.Active,
            CreatedAt = DateTimeOffset.UtcNow,
            SystemChannelTemplate = new SystemChannelTemplate
            {
                Id = templateId,
                Code = channelCode,
                DisplayName = channelCode,
                ApiBaseUrl = "https://example.test",
                ApiVersion = "v3",
            },
        };
    }

    /// <summary>
    /// Mirrors SchedulerHostedService.ComputeNextRunAt independently: the cron is evaluated in
    /// the tenant's local wall-clock time and the result is converted back to UTC.
    /// </summary>
    private static DateTimeOffset NextHourlyBoundary(TimeZoneInfo timeZone, DateTimeOffset fromUtc)
    {
        DateTime local = TimeZoneInfo.ConvertTime(fromUtc, timeZone).DateTime;
        DateTime truncated = new DateTime(local.Year, local.Month, local.Day, local.Hour, 0, 0, DateTimeKind.Unspecified);
        DateTime nextLocal = truncated.AddHours(1);
        DateTime nextUtc = TimeZoneInfo.ConvertTimeToUtc(nextLocal, timeZone);
        return new DateTimeOffset(nextUtc, TimeSpan.Zero);
    }

    /// <summary>
    /// Invokes one scheduler pass. TickAsync is private by design (the only public entry point
    /// is the PeriodicTimer loop, which would make every test wait a full interval), so the
    /// single-tick scenarios call it directly and the loop itself is covered separately by
    /// <see cref="ExecuteAsync_WhenATickThrows_KeepsTicking"/>.
    /// </summary>
    private static async Task RunSingleTickAsync(SchedulerHostedService scheduler)
    {
        MethodInfo? tickMethod = typeof(SchedulerHostedService)
            .GetMethod("TickAsync", BindingFlags.Instance | BindingFlags.NonPublic);

        tickMethod.Should().NotBeNull("SchedulerHostedService is expected to expose a private TickAsync");

        object? result = tickMethod!.Invoke(scheduler, new object[] { CancellationToken.None });
        await (Task)result!;
    }

    [Theory]
    [InlineData("wildberries")]
    [InlineData("WiLdBeRrIeS")]
    public async Task Tick_FutureWildberriesSlot_KeepsScheduleDueThenCreatesRun(string code)
    {
        JobSchedule schedule = BuildSchedule(JobType.WbOrdersImport);
        Connection connection = BuildConnection();
        connection.SystemChannelTemplate = new SystemChannelTemplate { Id = connection.SystemChannelTemplateId, Code = code, DisplayName = code, ApiBaseUrl = "https://example.test", ApiVersion = "v3" };
        DateTimeOffset? originalNextRunAt = schedule.NextRunAt;
        SetupDueSchedules(schedule);
        _connectionRepositoryMock.Setup(r => r.FindByIdWithTemplateAsync(_connectionId, It.IsAny<CancellationToken>())).ReturnsAsync(connection);
        Mock<IChannelRateLimiter> limiter = new Mock<IChannelRateLimiter>();
        limiter.SetupSequence(r => r.GetNextRequestAllowedAtAsync(It.IsAny<RateLimitScope>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(DateTimeOffset.UtcNow.AddHours(3))
            .ReturnsAsync(DateTimeOffset.MinValue);
        SchedulerHostedService scheduler = BuildGateScheduler(limiter);

        await RunSingleTickAsync(scheduler);

        schedule.NextRunAt.Should().Be(originalNextRunAt);
        schedule.LastRunAt.Should().BeNull();
        _jobRunRepositoryMock.Verify(r => r.CreateAsync(It.IsAny<JobRun>(), It.IsAny<CancellationToken>()), Times.Never);
        _scheduleRepositoryMock.Verify(r => r.UpdateAsync(It.IsAny<JobSchedule>(), It.IsAny<CancellationToken>()), Times.Never);

        await RunSingleTickAsync(scheduler);

        _jobRunRepositoryMock.Verify(r => r.CreateAsync(It.Is<JobRun>(j => j.JobType == JobType.WbOrdersImport && j.Status == JobStatus.Pending), It.IsAny<CancellationToken>()), Times.Once);
        schedule.NextRunAt!.Value.Should().BeAfter(originalNextRunAt!.Value);
    }

    [Fact]
    public async Task Tick_FutureWildberriesSlot_UsesWildberriesSupplierOrdersScope()
    {
        // The channel-neutral limiter must still be asked about the Wildberries orders bucket,
        // otherwise a fresh Ozon bucket (always empty) would let every tick through.
        JobSchedule schedule = BuildSchedule(JobType.WbOrdersImport);
        Connection connection = BuildConnection(ChannelCatalog.WildberriesCode);
        SetupDueSchedules(schedule);
        _connectionRepositoryMock.Setup(r => r.FindByIdWithTemplateAsync(_connectionId, It.IsAny<CancellationToken>())).ReturnsAsync(connection);
        Mock<IChannelRateLimiter> limiter = BuildOrdersRateLimiter();
        SchedulerHostedService scheduler = BuildGateScheduler(limiter);

        await RunSingleTickAsync(scheduler);

        limiter.Verify(
            l => l.GetNextRequestAllowedAtAsync(
                It.Is<RateLimitScope>(s =>
                    s.ChannelCode == ChannelCatalog.WildberriesCode
                    && s.ApiKey == connection.ApiKey
                    && s.Method == WildberriesApiMethodRegistry.SupplierOrders),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Tick_OzonOrdersImportFbo_UsesOzonPostingFboListScope()
    {
        JobSchedule schedule = BuildSchedule(JobType.OzonOrdersImportFbo);
        Connection connection = BuildConnection(ChannelCatalog.OzonCode);
        SetupDueSchedules(schedule);
        _connectionRepositoryMock.Setup(r => r.FindByIdWithTemplateAsync(_connectionId, It.IsAny<CancellationToken>())).ReturnsAsync(connection);
        Mock<IChannelRateLimiter> limiter = BuildOrdersRateLimiter();
        SchedulerHostedService scheduler = BuildGateScheduler(limiter);

        await RunSingleTickAsync(scheduler);

        limiter.Verify(
            l => l.GetNextRequestAllowedAtAsync(
                It.Is<RateLimitScope>(s =>
                    s.ChannelCode == ChannelCatalog.OzonCode
                    && s.ApiKey == connection.ApiKey
                    && s.Method == OrdersRateLimiterMethods.OzonPostingFboList),
                It.IsAny<CancellationToken>()),
            Times.Once);
        _jobRunRepositoryMock.Verify(
            r => r.CreateAsync(It.Is<JobRun>(j => j.JobType == JobType.OzonOrdersImportFbo), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Theory]
    [InlineData(JobType.ProductsImport, ChannelCatalog.WildberriesCode)]
    [InlineData(JobType.WbOrdersImport, "yandex.kit")]
    [InlineData(JobType.WbOrdersImport, "")]
    public async Task Tick_JobTypeNotMappedToChannel_DoesNotConsultLimiter(JobType type, string code)
    {
        // ProductsImport is paced by nothing here; an orders type on a channel without an orders
        // entry (or with no channel at all) is skipped before the limiter is ever resolved.
        Connection connection = BuildConnection();
        connection.SystemChannelTemplate = new SystemChannelTemplate { Id = connection.SystemChannelTemplateId, Code = code, DisplayName = code, ApiBaseUrl = "https://example.test", ApiVersion = "v3" };
        _connectionRepositoryMock.Setup(r => r.FindByIdWithTemplateAsync(_connectionId, It.IsAny<CancellationToken>())).ReturnsAsync(connection);
        SetupDueSchedules(BuildSchedule(type));
        Mock<IChannelRateLimiter> limiter = new Mock<IChannelRateLimiter>(MockBehavior.Strict);

        await RunSingleTickAsync(BuildGateScheduler(limiter));

        limiter.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Tick_ActiveJob_DoesNotConsultLimiter()
    {
        SetupDueSchedules(BuildSchedule(JobType.WbOrdersImport));
        _jobRunRepositoryMock.Setup(r => r.HasActiveJobAsync(_connectionId, JobType.WbOrdersImport, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        Mock<IChannelRateLimiter> limiter = new Mock<IChannelRateLimiter>(MockBehavior.Strict);

        await RunSingleTickAsync(BuildGateScheduler(limiter));

        limiter.VerifyNoOtherCalls();
        _jobRunRepositoryMock.Verify(r => r.CreateAsync(It.IsAny<JobRun>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private SchedulerHostedService BuildGateScheduler(Mock<IChannelRateLimiter> limiter)
    {
        return BuildScheduler(ordersRateLimiter: limiter.Object);
    }

    // ── Sequential Ozon execution and tenant parallelism ────────────────────────────────────────

    [Theory]
    [InlineData(JobType.OzonOrdersImportFbs)]
    [InlineData(JobType.OzonOrdersImportFbo)]
    public async Task Tick_AnotherOzonOrdersJobIsActive_SkipsScheduleAndDoesNotAdvanceNextRunAt(JobType scheduleJobType)
    {
        // FBO and FBS share one connection and one rate-limiter bucket: whichever fires second has to
        // wait, and its schedule must stay due so the next tick picks it up once the first finishes.
        _connectionRepositoryMock
            .Setup(r => r.FindByIdWithTemplateAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildConnection(ChannelCatalog.OzonCode));

        JobSchedule schedule = BuildSchedule(scheduleJobType);
        SetupDueSchedules(schedule);
        DateTimeOffset? nextRunAtBeforeTick = schedule.NextRunAt;

        _jobRunRepositoryMock
            .Setup(r => r.HasActiveOzonOrdersJobAsync(_connectionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        SchedulerHostedService scheduler = BuildScheduler();

        await RunSingleTickAsync(scheduler);

        _jobRunRepositoryMock.Verify(
            r => r.CreateAsync(It.IsAny<JobRun>(), It.IsAny<CancellationToken>()),
            Times.Never);
        _scheduleRepositoryMock.Verify(
            r => r.UpdateAsync(It.IsAny<JobSchedule>(), It.IsAny<CancellationToken>()),
            Times.Never);
        schedule.NextRunAt.Should().Be(nextRunAtBeforeTick, "a skipped tick must leave the schedule due");
        schedule.LastRunAt.Should().BeNull();
    }

    [Fact]
    public async Task Tick_OzonSchedule_UsesTheCrossSchemaGate_NotThePerTypeOne()
    {
        // Regression guard: falling back to HasActiveJobAsync would let FBS start while FBO runs,
        // because each type only ever sees its own active row.
        _connectionRepositoryMock
            .Setup(r => r.FindByIdWithTemplateAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildConnection(ChannelCatalog.OzonCode));

        SetupDueSchedules(BuildSchedule(JobType.OzonOrdersImportFbs));

        _jobRunRepositoryMock
            .Setup(r => r.HasActiveJobAsync(It.IsAny<Guid>(), It.IsAny<JobType>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        SchedulerHostedService scheduler = BuildScheduler();

        await RunSingleTickAsync(scheduler);

        _jobRunRepositoryMock.Verify(
            r => r.HasActiveOzonOrdersJobAsync(_connectionId, It.IsAny<CancellationToken>()),
            Times.Once);
        _jobRunRepositoryMock.Verify(
            r => r.CreateAsync(It.Is<JobRun>(j => j.JobType == JobType.OzonOrdersImportFbs), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Tick_WildberriesSchedule_DoesNotConsultTheOzonCrossSchemaGate()
    {
        SetupDueSchedules(BuildSchedule(JobType.WbOrdersImport));

        SchedulerHostedService scheduler = BuildScheduler();

        await RunSingleTickAsync(scheduler);

        _jobRunRepositoryMock.Verify(
            r => r.HasActiveOzonOrdersJobAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
        _jobRunRepositoryMock.Verify(
            r => r.HasActiveJobAsync(_connectionId, JobType.WbOrdersImport, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Tick_TenantParallelismLimitReached_SkipsScheduleAndDoesNotAdvanceNextRunAt(int parallelism)
    {
        _connectionRepositoryMock
            .Setup(r => r.FindByIdWithTemplateAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildConnection(ChannelCatalog.OzonCode));

        JobSchedule schedule = BuildSchedule(JobType.OzonOrdersImportFbo);
        SetupDueSchedules(schedule);
        DateTimeOffset? nextRunAtBeforeTick = schedule.NextRunAt;

        _tenantSettingsProviderMock
            .Setup(p => p.GetMaxBackgroundJobsParallelismAsync(_tenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(parallelism);
        _jobRunRepositoryMock
            .Setup(r => r.CountRunningJobsAsync(_tenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(parallelism);

        SchedulerHostedService scheduler = BuildScheduler();

        await RunSingleTickAsync(scheduler);

        _jobRunRepositoryMock.Verify(
            r => r.CreateAsync(It.IsAny<JobRun>(), It.IsAny<CancellationToken>()),
            Times.Never,
            "creating a Pending run while the tenant slot is full only hides why the schedule did not fire");
        _scheduleRepositoryMock.Verify(
            r => r.UpdateAsync(It.IsAny<JobSchedule>(), It.IsAny<CancellationToken>()),
            Times.Never);
        schedule.NextRunAt.Should().Be(nextRunAtBeforeTick);
    }

    [Fact]
    public async Task Tick_TenantParallelismLimitReached_SkipsBeforeConsultingTheRateLimiter()
    {
        // The tenant-wide gate is cheaper and stricter than the rate-limiter pre-check, so a full
        // tenant must not even reach the limiter.
        SetupDueSchedules(BuildSchedule(JobType.WbOrdersImport));

        _tenantSettingsProviderMock
            .Setup(p => p.GetMaxBackgroundJobsParallelismAsync(_tenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);
        _jobRunRepositoryMock
            .Setup(r => r.CountRunningJobsAsync(_tenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        Mock<IChannelRateLimiter> limiter = new Mock<IChannelRateLimiter>(MockBehavior.Strict);

        await RunSingleTickAsync(BuildGateScheduler(limiter));

        limiter.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Tick_RunningCountBelowLimit_CreatesTheJobRun()
    {
        _connectionRepositoryMock
            .Setup(r => r.FindByIdWithTemplateAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildConnection(ChannelCatalog.OzonCode));

        SetupDueSchedules(BuildSchedule(JobType.OzonOrdersImportFbo));

        _tenantSettingsProviderMock
            .Setup(p => p.GetMaxBackgroundJobsParallelismAsync(_tenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(2);
        _jobRunRepositoryMock
            .Setup(r => r.CountRunningJobsAsync(_tenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        SchedulerHostedService scheduler = BuildScheduler();

        await RunSingleTickAsync(scheduler);

        _jobRunRepositoryMock.Verify(
            r => r.CreateAsync(It.Is<JobRun>(j => j.JobType == JobType.OzonOrdersImportFbo), It.IsAny<CancellationToken>()),
            Times.Once);
    }
}
