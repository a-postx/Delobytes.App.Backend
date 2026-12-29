using Delobytes.App.Backend.Contracts.Accounting;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Contracts.Tenancy;
using Delobytes.App.Backend.Integrations.Application.Events;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Application.Options;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Domain.Enums;
using Delobytes.App.Backend.Integrations.Infrastructure.BackgroundServices;
using Delobytes.App.Backend.Integrations.Infrastructure.SalesChannels;
using Delobytes.Testing;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Integrations.Tests.BackgroundServices;

/// <summary>
/// Tests WorkerHostedService: it fans out over tenants, dispatches at most
/// (Tenant.MaxBackgroundJobsParallelism − Running) Pending JobRuns per tenant, and turns each
/// dispatch into the internal event that actually starts the orchestration consumer.
/// </summary>
[Collection("BackgroundServices")]
public partial class WorkerHostedServiceTests
{
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _connectionId = Guid.NewGuid();
    private readonly Mock<ITenantDirectory> _tenantDirectoryMock = new Mock<ITenantDirectory>();
    private readonly Mock<IJobRunRepository> _jobRunRepositoryMock = new Mock<IJobRunRepository>();
    private readonly Mock<ITenantEntitlementsProvider> _entitlementsProviderMock = new Mock<ITenantEntitlementsProvider>();
    private readonly Mock<IEventPublisher> _eventPublisherMock = new Mock<IEventPublisher>();
    private readonly StubTenantContextSetter _tenantContext = new StubTenantContextSetter();

    public WorkerHostedServiceTests()
    {
        _tenantDirectoryMock
            .Setup(r => r.GetActiveTenantIdsAsync(It.IsAny<Guid?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Guid> { _tenantId });

        _entitlementsProviderMock
            .Setup(p => p.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildEntitlements(1));

        _jobRunRepositoryMock
            .Setup(r => r.CountRunningJobsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(0);

        _jobRunRepositoryMock
            .Setup(r => r.GetPendingJobsAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<JobRun>());

        _jobRunRepositoryMock
            .Setup(r => r.HasRunningOzonOrdersJobAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        _jobRunRepositoryMock
            .Setup(r => r.TryStartPendingAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        _eventPublisherMock
            .Setup(p => p.PublishAsync(It.IsAny<It.IsAnyType>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
    }

    // ── Dispatch ────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Tick_WhenNoActiveTenants_DoesNothing()
    {
        _tenantDirectoryMock
            .Setup(r => r.GetActiveTenantIdsAsync(It.IsAny<Guid?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Guid>());

        WorkerHostedService worker = BuildWorker();

        await RunSingleTickAsync(worker);

        _jobRunRepositoryMock.Verify(
            r => r.GetPendingJobsAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()),
            Times.Never);
        _eventPublisherMock.Verify(
            p => p.PublishAsync(It.IsAny<It.IsAnyType>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Tick_WhenPageIsFull_RequestsNextPageWithLastReturnedIdAsCursor()
    {
        const int pageSize = 3;

        List<Guid> firstPage = Enumerable.Range(0, pageSize)
            .Select(_ => Guid.NewGuid())
            .ToList();
        Guid lastOnFirstPage = firstPage[^1];
        Guid secondPageTenantId = Guid.NewGuid();

        _tenantDirectoryMock
            .Setup(r => r.GetActiveTenantIdsAsync(null, It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(firstPage);
        _tenantDirectoryMock
            .Setup(r => r.GetActiveTenantIdsAsync(lastOnFirstPage, It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Guid> { secondPageTenantId });

        WorkerHostedService worker = BuildWorker(tenantPageSize: pageSize);

        await RunSingleTickAsync(worker);

        _tenantDirectoryMock.Verify(
            r => r.GetActiveTenantIdsAsync(lastOnFirstPage, pageSize, It.IsAny<CancellationToken>()),
            Times.Once);
        _jobRunRepositoryMock.Verify(
            r => r.GetPendingJobsAsync(secondPageTenantId, It.IsAny<int>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Tick_WhenNoJobsArePending_PublishesNothing()
    {
        WorkerHostedService worker = BuildWorker();

        await RunSingleTickAsync(worker);

        _eventPublisherMock.Verify(
            p => p.PublishAsync(It.IsAny<It.IsAnyType>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Tick_PendingProductsImport_PublishesProductsImportRequestedEvent()
    {
        JobRun pending = BuildJobRun(JobType.ProductsImport);
        SetupPending(pending);

        WorkerHostedService worker = BuildWorker();

        await RunSingleTickAsync(worker);

        _eventPublisherMock.Verify(
            p => p.PublishAsync(
                It.Is<ProductsImportRequestedEvent>(e =>
                    e.JobRunId == pending.Id && e.ConnectionId == _connectionId),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Tick_PendingOrdersImport_PublishesOrdersImportRequestedEvent()
    {
        JobRun pending = BuildJobRun(JobType.WbOrdersImport);
        SetupPending(pending);

        WorkerHostedService worker = BuildWorker();

        await RunSingleTickAsync(worker);

        _eventPublisherMock.Verify(
            p => p.PublishAsync(
                It.Is<OrdersImportRequestedEvent>(e =>
                    e.JobRunId == pending.Id && e.ConnectionId == _connectionId),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Tick_ClaimRejected_SkipsJobAndPublishesNothing()
    {
        JobRun pending = BuildJobRun(JobType.WbOrdersImport);
        SetupPending(pending);
        _jobRunRepositoryMock
            .Setup(r => r.TryStartPendingAsync(pending.Id, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        WorkerHostedService worker = BuildWorker();

        await RunSingleTickAsync(worker);

        _eventPublisherMock.Verify(
            p => p.PublishAsync(It.IsAny<It.IsAnyType>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Tick_OzonOrdersJob_WhenSiblingOrdersRunIsRunning_WaitsWithoutClaiming()
    {
        JobRun pending = BuildJobRun(JobType.OzonOrdersImportFbs);
        SetupPending(pending);
        _jobRunRepositoryMock
            .Setup(r => r.HasRunningOzonOrdersJobAsync(_connectionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        WorkerHostedService worker = BuildWorker();

        await RunSingleTickAsync(worker);

        _jobRunRepositoryMock.Verify(
            r => r.TryStartPendingAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()),
            Times.Never);
        _eventPublisherMock.Verify(
            p => p.PublishAsync(It.IsAny<It.IsAnyType>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Tick_WhenPublishingFails_RevertsClaimedJobToPending()
    {
        JobRun pending = BuildJobRun(JobType.WbOrdersImport);
        SetupPending(pending);
        _eventPublisherMock
            .Setup(p => p.PublishAsync(It.IsAny<It.IsAnyType>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("broker unavailable"));

        WorkerHostedService worker = BuildWorker();

        await RunSingleTickAsync(worker);

        _jobRunRepositoryMock.Verify(
            r => r.RevertStartAsync(pending.Id, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Tick_UnsupportedJobType_PublishesNothing()
    {
        // An undefined job type has no consumer; publishing an event nobody handles would strand
        // the job in Pending with no trace of why.
        JobRun pending = BuildJobRun((JobType)99);
        SetupPending(pending);

        WorkerHostedService worker = BuildWorker();

        await RunSingleTickAsync(worker);

        _eventPublisherMock.Verify(
            p => p.PublishAsync(It.IsAny<It.IsAnyType>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    // ── Parallelism ─────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Tick_RequestsOnlyAvailableSlots_AsThePendingLimit()
    {
        // parallelism = 3, running = 1 → at most 2 more may start.
        _entitlementsProviderMock
            .Setup(p => p.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildEntitlements(3));
        _jobRunRepositoryMock
            .Setup(r => r.CountRunningJobsAsync(_tenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        WorkerHostedService worker = BuildWorker();

        await RunSingleTickAsync(worker);

        _jobRunRepositoryMock.Verify(
            r => r.GetPendingJobsAsync(_tenantId, 2, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Tick_WhenRunningJobsFillTheLimit_DoesNotQueryPendingJobs()
    {
        _jobRunRepositoryMock
            .Setup(r => r.CountRunningJobsAsync(_tenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        WorkerHostedService worker = BuildWorker();

        await RunSingleTickAsync(worker);

        _jobRunRepositoryMock.Verify(
            r => r.GetPendingJobsAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()),
            Times.Never);
        _eventPublisherMock.Verify(
            p => p.PublishAsync(It.IsAny<It.IsAnyType>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Tick_WhenParallelismIsZero_SkipsTheTenantEntirely()
    {
        _entitlementsProviderMock
            .Setup(p => p.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildEntitlements(0));

        WorkerHostedService worker = BuildWorker();

        await RunSingleTickAsync(worker);

        _jobRunRepositoryMock.Verify(
            r => r.CountRunningJobsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
        _jobRunRepositoryMock.Verify(
            r => r.GetPendingJobsAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Tick_WhenParallelismIsNegative_SkipsTheTenantEntirely()
    {
        // A mis-seeded negative value must not be read as "unlimited".
        _entitlementsProviderMock
            .Setup(p => p.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildEntitlements(-1));

        WorkerHostedService worker = BuildWorker();

        await RunSingleTickAsync(worker);

        _jobRunRepositoryMock.Verify(
            r => r.GetPendingJobsAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Tick_DispatchesEveryPendingJobReturnedWithinTheLimit()
    {
        JobRun first = BuildJobRun(JobType.WbOrdersImport);
        JobRun second = BuildJobRun(JobType.ProductsImport);
        SetupPending(first, second);
        _entitlementsProviderMock
            .Setup(p => p.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildEntitlements(2));

        WorkerHostedService worker = BuildWorker();

        await RunSingleTickAsync(worker);

        _eventPublisherMock.Verify(
            p => p.PublishAsync(It.IsAny<It.IsAnyType>(), It.IsAny<CancellationToken>()),
            Times.Exactly(2));
    }

    // ── Tenant fan-out and fault isolation ──────────────────────────────────────────

    [Fact]
    public async Task Tick_MultipleTenants_DispatchUsingEachTenantsOwnParallelism()
    {
        Guid tenantAId = Guid.NewGuid();
        Guid tenantBId = Guid.NewGuid();

        _tenantDirectoryMock
            .Setup(r => r.GetActiveTenantIdsAsync(It.IsAny<Guid?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Guid> { tenantAId, tenantBId });

        // The provider resolves the limit for the ambient tenant the worker has just switched to,
        // so the two tenants are served in the order the directory returned them.
        _entitlementsProviderMock
            .SetupSequence(p => p.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildEntitlements(5))
            .ReturnsAsync(BuildEntitlements(2));

        WorkerHostedService worker = BuildWorker();

        await RunSingleTickAsync(worker);

        _jobRunRepositoryMock.Verify(
            r => r.GetPendingJobsAsync(tenantAId, 5, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()),
            Times.Once);
        _jobRunRepositoryMock.Verify(
            r => r.GetPendingJobsAsync(tenantBId, 2, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Tick_OneTenantFails_DoesNotPreventTheOtherFromBeingDispatched()
    {
        Guid failingTenantId = Guid.NewGuid();
        Guid healthyTenantId = Guid.NewGuid();

        _tenantDirectoryMock
            .Setup(r => r.GetActiveTenantIdsAsync(It.IsAny<Guid?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Guid> { failingTenantId, healthyTenantId });

        // The failing tenant is served first; the healthy one must still be dispatched afterwards.
        _entitlementsProviderMock
            .SetupSequence(p => p.GetAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("tenant not found"))
            .ReturnsAsync(BuildEntitlements(1));

        JobRun pending = BuildJobRun(JobType.WbOrdersImport);
        _jobRunRepositoryMock
            .Setup(r => r.GetPendingJobsAsync(healthyTenantId, It.IsAny<int>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<JobRun> { pending });

        WorkerHostedService worker = BuildWorker();

        await RunSingleTickAsync(worker);

        _eventPublisherMock.Verify(
            p => p.PublishAsync(
                It.Is<OrdersImportRequestedEvent>(e => e.JobRunId == pending.Id),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Tick_WhenPublishingFailsForOneJob_StillAttemptsTheNextTenant()
    {
        Guid tenantAId = Guid.NewGuid();
        Guid tenantBId = Guid.NewGuid();

        _tenantDirectoryMock
            .Setup(r => r.GetActiveTenantIdsAsync(It.IsAny<Guid?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Guid> { tenantAId, tenantBId });

        _entitlementsProviderMock
            .Setup(p => p.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildEntitlements(1));

        JobRun tenantAJob = BuildJobRun(JobType.WbOrdersImport);
        JobRun tenantBJob = BuildJobRun(JobType.WbOrdersImport);

        _jobRunRepositoryMock
            .Setup(r => r.GetPendingJobsAsync(tenantAId, It.IsAny<int>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<JobRun> { tenantAJob });
        _jobRunRepositoryMock
            .Setup(r => r.GetPendingJobsAsync(tenantBId, It.IsAny<int>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<JobRun> { tenantBJob });

        _eventPublisherMock
            .SetupSequence(p => p.PublishAsync(It.IsAny<It.IsAnyType>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("broker unavailable"))
            .Returns(Task.CompletedTask);

        WorkerHostedService worker = BuildWorker();

        await RunSingleTickAsync(worker);

        _eventPublisherMock.Verify(
            p => p.PublishAsync(
                It.Is<OrdersImportRequestedEvent>(e => e.JobRunId == tenantBJob.Id),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ExecuteAsync_WhenATickThrows_KeepsTicking()
    {
        _tenantDirectoryMock
            .SetupSequence(r => r.GetActiveTenantIdsAsync(It.IsAny<Guid?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("db unavailable"))
            .ReturnsAsync(new List<Guid> { _tenantId });

        WorkerHostedService worker = BuildWorker(tickIntervalSeconds: 1);

        await worker.StartAsync(CancellationToken.None);

        await Wait.UntilAsync(
            () => _jobRunRepositoryMock.Invocations.Any(i => i.Method.Name == nameof(IJobRunRepository.GetPendingJobsAsync)),
            TimeSpan.FromSeconds(20));

        await worker.StopAsync(CancellationToken.None);

        _jobRunRepositoryMock.Verify(
            r => r.GetPendingJobsAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()),
            Times.AtLeastOnce);
    }

    // ── Helpers ─────────────────────────────────────────────────────────────────────

    private WorkerHostedService BuildWorker(int tickIntervalSeconds = 3600, int tenantPageSize = 200)
    {
        ServiceCollection services = new ServiceCollection();
        services.AddSingleton(_tenantDirectoryMock.Object);
        services.AddSingleton(_jobRunRepositoryMock.Object);
        services.AddSingleton(_entitlementsProviderMock.Object);
        services.AddSingleton(_eventPublisherMock.Object);
        services.AddSingleton<ITenantContextSetter>(_tenantContext);

        // ProcessTenantAsync resolves ICorrelationScope to open a chain per JobRun dispatch; the
        // worker does not surface the correlation id, so a no-op scope is enough here.
        services.AddScoped<ICorrelationScope, TestCorrelationScope>();

        ServiceProvider provider = services.BuildServiceProvider();

        return new WorkerHostedService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            Microsoft.Extensions.Options.Options.Create(new BackgroundJobsOptions { WorkerTickIntervalSeconds = tickIntervalSeconds, TenantPageSize = tenantPageSize }),
            NullLogger<WorkerHostedService>.Instance,
            TimeProvider.System,
            new ChannelJobTypeRegistry(new ChannelModule[] { new WildberriesChannelModule(), new OzonChannelModule() }));
    }

    private static TenantEntitlements BuildEntitlements(int parallelism)
    {
        return new TenantEntitlements
        {
            Status = TenantSubscriptionStatus.Active,
            MaxBackgroundJobsParallelism = parallelism,
        };
    }

    private void SetupPending(params JobRun[] jobs)
    {
        _jobRunRepositoryMock
            .Setup(r => r.GetPendingJobsAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(jobs.ToList());
    }

    private JobRun BuildJobRun(JobType jobType)
    {
        return new JobRun
        {
            Id = Guid.NewGuid(),
            ConnectionId = _connectionId,
            JobType = jobType,
            Status = JobStatus.Pending,
            RequestedByUserId = null,
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }

    /// <summary>
    /// Invokes one worker pass. TickAsync is private by design (the public entry point is the
    /// PeriodicTimer loop, which would make every test wait a full interval), so single-tick
    /// scenarios call it directly while the loop itself is covered by
    /// <see cref="ExecuteAsync_WhenATickThrows_KeepsTicking"/>.
    /// </summary>
    private static async Task RunSingleTickAsync(WorkerHostedService worker)
    {
        await worker.TickAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Tick_DeferredPending_IsDispatchedOnlyWhenRepositoryReportsItDue()
    {
        JobRun pending = BuildJobRun(JobType.WbOrdersImport);
        pending.NotBefore = DateTimeOffset.UtcNow.AddHours(3);
        DateTimeOffset observedNow = default;
        _jobRunRepositoryMock.Setup(r => r.GetPendingJobsAsync(_tenantId, It.IsAny<int>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Returns((Guid tenantId, int limit, DateTimeOffset now, CancellationToken token) =>
            {
                observedNow = now;
                return Task.FromResult(pending.NotBefore <= now ? new List<JobRun> { pending } : new List<JobRun>());
            });
        WorkerHostedService worker = BuildWorker();
        DateTimeOffset before = DateTimeOffset.UtcNow;

        await RunSingleTickAsync(worker);

        observedNow.Should().BeOnOrAfter(before);
        observedNow.Should().BeOnOrBefore(DateTimeOffset.UtcNow);
        _eventPublisherMock.Verify(p => p.PublishAsync(It.IsAny<OrdersImportRequestedEvent>(), It.IsAny<CancellationToken>()), Times.Never);
        pending.NotBefore = observedNow;

        await RunSingleTickAsync(worker);

        _eventPublisherMock.Verify(p => p.PublishAsync(It.Is<OrdersImportRequestedEvent>(e => e.JobRunId == pending.Id), It.IsAny<CancellationToken>()), Times.Once);
    }
}

internal sealed class TestCorrelationScope : ICorrelationScope
{
    public IDisposable BeginNew()
    {
        return new NoopHandle();
    }

    private sealed class NoopHandle : IDisposable
    {
        public void Dispose()
        {
        }
    }
}
