using Delobytes.App.Backend.Contracts.Accounting;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Contracts.Tenancy;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Application.Jobs;
using Delobytes.App.Backend.Integrations.Application.Models;
using Delobytes.App.Backend.Integrations.Application.Options;
using Delobytes.App.Backend.Integrations.Application.SalesChannels;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Domain.Enums;
using Delobytes.App.Backend.Integrations.Infrastructure.BackgroundServices;
using Delobytes.App.Backend.Integrations.Infrastructure.SalesChannels;
using Delobytes.Testing;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Integrations.Tests.BackgroundServices;

/// <summary>
/// Tests SchedulerHostedService as the producer of the background pipeline: per tick it turns
/// each due JobSchedule into a Pending JobRun and advances NextRunAt in the tenant's time zone.
/// It does not check active runs, tenant parallelism or rate-limit slots — queueing every due
/// occurrence is intentional; dispatch and every execution limit belong to WorkerHostedService.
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
    private readonly Mock<ITenantEntitlementsProvider> _entitlementsProviderMock = new Mock<ITenantEntitlementsProvider>();
    private readonly StubTenantContextSetter _tenantContext = new StubTenantContextSetter();

    public SchedulerHostedServiceTests()
    {
        _connectionRepositoryMock
            .Setup(r => r.FindByIdWithTemplateAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildConnection());

        _tenantSettingsProviderMock
            .Setup(p => p.GetAccountingSettingsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TenantAccountingSettings { Currency = "RUB", TimeZoneId = "UTC" });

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

    // ── Producer model: due occurrences are queued without execution checks ───────────

    [Fact]
    public async Task Tick_WhenActiveJobExists_StillQueuesRunAndAdvancesSchedule()
    {
        JobSchedule schedule = BuildSchedule(JobType.WbOrdersImport);
        SetupDueSchedules(schedule);
        DateTimeOffset? nextRunAtBeforeTick = schedule.NextRunAt;

        _jobRunRepositoryMock
            .Setup(r => r.HasActiveJobAsync(_connectionId, JobType.WbOrdersImport, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        _jobRunRepositoryMock
            .Setup(r => r.CountRunningJobsAsync(_tenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(10);
        _entitlementsProviderMock
            .Setup(p => p.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildEntitlements(1));

        SchedulerHostedService scheduler = BuildScheduler();

        await RunSingleTickAsync(scheduler);

        _jobRunRepositoryMock.Verify(
            r => r.CreateAsync(
                It.Is<JobRun>(j => j.JobType == JobType.WbOrdersImport && j.Status == JobStatus.Pending),
                It.IsAny<CancellationToken>()),
            Times.Once);
        _scheduleRepositoryMock.Verify(
            r => r.UpdateAsync(schedule, It.IsAny<CancellationToken>()),
            Times.Once);
        schedule.LastRunAt.Should().NotBeNull();
        schedule.NextRunAt.Should().NotBe(nextRunAtBeforeTick);
        _jobRunRepositoryMock.Verify(
            r => r.HasActiveJobAsync(It.IsAny<Guid>(), It.IsAny<JobType>(), It.IsAny<CancellationToken>()),
            Times.Never);
        _jobRunRepositoryMock.Verify(
            r => r.HasActiveOzonOrdersJobAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
        _jobRunRepositoryMock.Verify(
            r => r.CountRunningJobsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
        _entitlementsProviderMock.Verify(
            p => p.GetAsync(It.IsAny<CancellationToken>()),
            Times.Never);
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
            .Setup(p => p.GetAccountingSettingsAsync(It.IsAny<CancellationToken>()))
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
            p => p.GetAccountingSettingsAsync(It.IsAny<CancellationToken>()),
            Times.Once);

        schedule.NextRunAt.Should().NotBeNull();
        schedule.NextRunAt!.Value.Should().BeOneOf(new[] { before, after });
        schedule.NextRunAt.Value.Offset.Should().Be(TimeSpan.Zero, "NextRunAt is persisted in UTC");
    }

    [Fact]
    public async Task Tick_WhenTenantTimeZoneIsUnknown_FallsBackToUtcInsteadOfFailing()
    {
        _tenantSettingsProviderMock
            .Setup(p => p.GetAccountingSettingsAsync(It.IsAny<CancellationToken>()))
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
            .Setup(p => p.GetAccountingSettingsAsync(It.IsAny<CancellationToken>()))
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
        // the time zone lookup runs once per schedule and reads the tenant the scheduler
        // has just set for that schedule's scope.
        _tenantSettingsProviderMock.Verify(
            p => p.GetAccountingSettingsAsync(It.IsAny<CancellationToken>()),
            Times.Exactly(2));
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

    private static TenantEntitlements BuildEntitlements(int parallelism)
    {
        return new TenantEntitlements
        {
            Status = TenantSubscriptionStatus.Active,
            MaxBackgroundJobsParallelism = parallelism,
        };
    }

    private SchedulerHostedService BuildScheduler(
        int tickIntervalSeconds = 3600,
        ILogger<SchedulerHostedService>? logger = null)
    {
        ServiceCollection services = new ServiceCollection();
        services.AddSingleton(_scheduleRepositoryMock.Object);
        services.AddSingleton(_jobRunRepositoryMock.Object);
        services.AddSingleton(_connectionRepositoryMock.Object);
        services.AddSingleton(_tenantSettingsProviderMock.Object);
        services.AddSingleton<ITenantContextSetter>(_tenantContext);
        services.AddSingleton<JobRunStarter>(new JobRunStarter(
            _jobRunRepositoryMock.Object,
            TimeProvider.System,
            NullLogger<JobRunStarter>.Instance));

        ServiceProvider provider = services.BuildServiceProvider();

        return new SchedulerHostedService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            Microsoft.Extensions.Options.Options.Create(new BackgroundJobsOptions { SchedulerTickIntervalSeconds = tickIntervalSeconds }),
            logger ?? NullLogger<SchedulerHostedService>.Instance,
            TimeProvider.System,
            new ChannelJobTypeRegistry(new ChannelModule[] { new WildberriesChannelModule(), new OzonChannelModule() }));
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
        await scheduler.TickAsync(CancellationToken.None);
    }

    // ── Producer model: Ozon and multi-run queueing ─────────────────────────────────

    [Theory]
    [InlineData(JobType.OzonOrdersImportFbs)]
    [InlineData(JobType.OzonOrdersImportFbo)]
    public async Task Tick_AnotherOzonOrdersJobIsActive_StillQueuesRunAndAdvancesSchedule(JobType scheduleJobType)
    {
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
            r => r.CreateAsync(
                It.Is<JobRun>(j => j.JobType == scheduleJobType && j.Status == JobStatus.Pending),
                It.IsAny<CancellationToken>()),
            Times.Once);
        _scheduleRepositoryMock.Verify(
            r => r.UpdateAsync(schedule, It.IsAny<CancellationToken>()),
            Times.Once);
        schedule.LastRunAt.Should().NotBeNull();
        schedule.NextRunAt.Should().NotBe(nextRunAtBeforeTick);
        _jobRunRepositoryMock.Verify(
            r => r.HasActiveOzonOrdersJobAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
        _jobRunRepositoryMock.Verify(
            r => r.HasActiveJobAsync(It.IsAny<Guid>(), It.IsAny<JobType>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Tick_TenantParallelismLimitReached_StillQueuesRunAndAdvancesSchedule(int parallelism)
    {
        _connectionRepositoryMock
            .Setup(r => r.FindByIdWithTemplateAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildConnection(ChannelCatalog.OzonCode));

        JobSchedule schedule = BuildSchedule(JobType.OzonOrdersImportFbo);
        SetupDueSchedules(schedule);
        DateTimeOffset? nextRunAtBeforeTick = schedule.NextRunAt;

        _entitlementsProviderMock
            .Setup(p => p.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildEntitlements(parallelism));
        _jobRunRepositoryMock
            .Setup(r => r.CountRunningJobsAsync(_tenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(parallelism);

        SchedulerHostedService scheduler = BuildScheduler();

        await RunSingleTickAsync(scheduler);

        _jobRunRepositoryMock.Verify(
            r => r.CreateAsync(
                It.Is<JobRun>(j => j.JobType == JobType.OzonOrdersImportFbo && j.Status == JobStatus.Pending),
                It.IsAny<CancellationToken>()),
            Times.Once);
        _scheduleRepositoryMock.Verify(
            r => r.UpdateAsync(schedule, It.IsAny<CancellationToken>()),
            Times.Once);
        schedule.LastRunAt.Should().NotBeNull();
        schedule.NextRunAt.Should().NotBe(nextRunAtBeforeTick);
        _jobRunRepositoryMock.Verify(
            r => r.CountRunningJobsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
        _entitlementsProviderMock.Verify(
            p => p.GetAsync(It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Tick_TwoDueSchedulesOfSameStream_QueuesBothRuns()
    {
        // Multiple queued executions of the same connection/type are valid: the worker serialises
        // them, the scheduler only materialises each due occurrence.
        JobSchedule first = BuildSchedule(JobType.WbOrdersImport);
        JobSchedule second = BuildSchedule(JobType.WbOrdersImport);
        SetupDueSchedules(first, second);

        SchedulerHostedService scheduler = BuildScheduler();

        await RunSingleTickAsync(scheduler);

        _jobRunRepositoryMock.Verify(
            r => r.CreateAsync(
                It.Is<JobRun>(j => j.ConnectionId == _connectionId
                    && j.JobType == JobType.WbOrdersImport
                    && j.Status == JobStatus.Pending),
                It.IsAny<CancellationToken>()),
            Times.Exactly(2));
        _scheduleRepositoryMock.Verify(
            r => r.UpdateAsync(It.IsAny<JobSchedule>(), It.IsAny<CancellationToken>()),
            Times.Exactly(2));
        _jobRunRepositoryMock.Verify(
            r => r.HasActiveJobAsync(It.IsAny<Guid>(), It.IsAny<JobType>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Tick_DueSchedule_DoesNotRequireRateLimiterOrEntitlementServices()
    {
        // The scheduler's DI scope intentionally does not register IChannelRateLimiter,
        // ITenantEntitlementsProvider or ITenantEntitlementsProvider; the run must still be queued.
        SetupDueSchedules(BuildSchedule(JobType.WbOrdersImport));

        SchedulerHostedService scheduler = BuildScheduler();

        await RunSingleTickAsync(scheduler);

        _jobRunRepositoryMock.Verify(
            r => r.CreateAsync(
                It.Is<JobRun>(j => j.JobType == JobType.WbOrdersImport && j.Status == JobStatus.Pending),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }
}
