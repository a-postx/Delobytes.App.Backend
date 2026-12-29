using Delobytes.App.Backend.Integrations.Application.DTOs.Sync;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Application.Jobs;
using Delobytes.App.Backend.Integrations.Application.Queries;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Domain.Enums;
using FluentAssertions;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Integrations.Tests.Queries;

public class GetSyncStatusQueryHandlerTests
{
    private readonly Mock<IConnectionRepository> _connections = new();
    private readonly Mock<IJobRunRepository> _jobRuns = new();
    private readonly Mock<IJobScheduleRepository> _schedules = new();
    private readonly Mock<IChannelJobTypeRegistry> _registry = new();
    private readonly FixedTimeProvider _time = new(new DateTimeOffset(2025, 12, 23, 11, 5, 0, TimeSpan.Zero));

    private GetSyncStatusQueryHandler CreateHandler()
    {
        return new GetSyncStatusQueryHandler(
            _connections.Object,
            _jobRuns.Object,
            _schedules.Object,
            _registry.Object,
            _time);
    }

    private static Connection BuildConnection(
        SystemChannelTemplate template,
        ConnectionStatus status = ConnectionStatus.Active)
    {
        return new Connection
        {
            Id = Guid.NewGuid(),
            ChannelId = Guid.NewGuid(),
            SystemChannelTemplateId = template.Id,
            Name = "WB",
            ApiKey = "key",
            Status = status,
            CreatedAt = DateTimeOffset.UtcNow,
            SystemChannelTemplate = template,
        };
    }

    private static SystemChannelTemplate BuildTemplate(string code = "wildberries", string displayName = "Wildberries")
    {
        return new SystemChannelTemplate
        {
            Id = Guid.NewGuid(),
            Code = code,
            DisplayName = displayName,
            IsActive = true,
        };
    }

    private void SetupBasics(
        List<Connection> connections,
        List<JobSchedule>? schedules = null,
        List<JobRunSyncSnapshot>? snapshots = null)
    {
        _connections.Setup(c => c.GetAllByTenantAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(connections);
        _schedules.Setup(s => s.GetByConnectionIdsAsync(
                It.IsAny<IReadOnlyCollection<Guid>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(schedules ?? new List<JobSchedule>());
        _jobRuns.Setup(r => r.GetSyncSnapshotsAsync(
                It.IsAny<IReadOnlyCollection<Guid>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(snapshots ?? new List<JobRunSyncSnapshot>());
    }

    private void SetupJobTypes(string templateCode, params JobType[] jobTypes)
    {
        _registry.Setup(r => r.GetJobTypes(templateCode, It.IsAny<ChannelJobKind>()))
            .Returns(jobTypes);
    }

    [Fact]
    public async Task Handle_FreshScheduledStream_IsOk()
    {
        SystemChannelTemplate template = BuildTemplate();
        Connection connection = BuildConnection(template);
        JobSchedule schedule = new JobSchedule
        {
            Id = Guid.NewGuid(),
            ConnectionId = connection.Id,
            JobType = JobType.WbOrdersImport,
            CronExpression = "0 * * * *",
            IsEnabled = true,
            NextRunAt = _time.Now.AddMinutes(55),
        };
        JobRunSyncSnapshot snapshot = new JobRunSyncSnapshot
        {
            ConnectionId = connection.Id,
            JobType = JobType.WbOrdersImport,
            LastStatus = JobStatus.Success,
            LastAttemptAt = _time.Now.AddMinutes(-5),
            LastSuccessAt = _time.Now.AddMinutes(-5),
        };

        SetupBasics(new List<Connection> { connection }, new List<JobSchedule> { schedule }, new List<JobRunSyncSnapshot> { snapshot });
        SetupJobTypes("wildberries", JobType.WbOrdersImport);

        GetSyncStatusResponse result = await CreateHandler().Handle(new GetSyncStatusQuery(), CancellationToken.None);

        SyncStreamDto stream = result.Streams.Should().ContainSingle().Which;
        stream.State.Should().Be(SyncStreamStates.Ok);
        stream.JobType.Should().Be("wb-orders-import");
        stream.NextRunAt.Should().Be(schedule.NextRunAt);
        stream.HasSchedule.Should().BeTrue();
        stream.ScheduleEnabled.Should().BeTrue();
        stream.LastSuccessAt.Should().Be(snapshot.LastSuccessAt);
        result.AsOf.Should().Be(_time.Now);
    }

    [Fact]
    public async Task Handle_SuccessOlderThanOrdersThreshold_IsStale()
    {
        SystemChannelTemplate template = BuildTemplate();
        Connection connection = BuildConnection(template);
        JobSchedule schedule = new JobSchedule
        {
            Id = Guid.NewGuid(),
            ConnectionId = connection.Id,
            JobType = JobType.WbOrdersImport,
            CronExpression = "0 * * * *",
            IsEnabled = true,
            NextRunAt = _time.Now.AddMinutes(10),
        };
        JobRunSyncSnapshot snapshot = new JobRunSyncSnapshot
        {
            ConnectionId = connection.Id,
            JobType = JobType.WbOrdersImport,
            LastStatus = JobStatus.Success,
            LastAttemptAt = _time.Now.AddHours(-7),
            LastSuccessAt = _time.Now.AddHours(-7),
        };

        SetupBasics(new List<Connection> { connection }, new List<JobSchedule> { schedule }, new List<JobRunSyncSnapshot> { snapshot });
        SetupJobTypes("wildberries", JobType.WbOrdersImport);

        GetSyncStatusResponse result = await CreateHandler().Handle(new GetSyncStatusQuery(), CancellationToken.None);

        result.Streams.Should().ContainSingle().Which.State.Should().Be(SyncStreamStates.Stale);
    }

    [Fact]
    public async Task Handle_FinanceStreamOlderThanOrdersThreshold_IsStillOk()
    {
        SystemChannelTemplate template = BuildTemplate();
        Connection connection = BuildConnection(template);
        JobSchedule schedule = new JobSchedule
        {
            Id = Guid.NewGuid(),
            ConnectionId = connection.Id,
            JobType = JobType.WbFinanceReportImport,
            CronExpression = "0 8 * * *",
            IsEnabled = true,
            NextRunAt = _time.Now.AddHours(21),
        };
        JobRunSyncSnapshot snapshot = new JobRunSyncSnapshot
        {
            ConnectionId = connection.Id,
            JobType = JobType.WbFinanceReportImport,
            LastStatus = JobStatus.Success,
            LastAttemptAt = _time.Now.AddHours(-20),
            LastSuccessAt = _time.Now.AddHours(-20),
        };

        SetupBasics(new List<Connection> { connection }, new List<JobSchedule> { schedule }, new List<JobRunSyncSnapshot> { snapshot });
        SetupJobTypes("wildberries", JobType.WbFinanceReportImport);

        GetSyncStatusResponse result = await CreateHandler().Handle(new GetSyncStatusQuery(), CancellationToken.None);

        result.Streams.Should().ContainSingle().Which.State.Should().Be(SyncStreamStates.Ok, "finance runs daily, so a 20-hour-old success is still fresh");
    }

    [Fact]
    public async Task Handle_LastRunFailed_IsFailedRegardlessOfSchedule()
    {
        SystemChannelTemplate template = BuildTemplate();
        Connection connection = BuildConnection(template);
        JobSchedule schedule = new JobSchedule
        {
            Id = Guid.NewGuid(),
            ConnectionId = connection.Id,
            JobType = JobType.WbOrdersImport,
            CronExpression = "0 * * * *",
            IsEnabled = true,
            NextRunAt = _time.Now.AddMinutes(30),
        };
        JobRunSyncSnapshot snapshot = new JobRunSyncSnapshot
        {
            ConnectionId = connection.Id,
            JobType = JobType.WbOrdersImport,
            LastStatus = JobStatus.Failed,
            LastAttemptAt = _time.Now.AddHours(-1),
            LastError = "boom",
            RecordsFailedLast = 2,
            LastSuccessAt = _time.Now.AddHours(-2),
        };

        SetupBasics(new List<Connection> { connection }, new List<JobSchedule> { schedule }, new List<JobRunSyncSnapshot> { snapshot });
        SetupJobTypes("wildberries", JobType.WbOrdersImport);

        SyncStreamDto stream = (await CreateHandler().Handle(new GetSyncStatusQuery(), CancellationToken.None))
            .Streams.Should().ContainSingle().Which;

        stream.State.Should().Be(SyncStreamStates.Failed);
        stream.LastError.Should().Be("boom");
        stream.RecordsFailedLast.Should().Be(2);
    }

    [Fact]
    public async Task Handle_PendingRun_IsPendingInsteadOfRunning()
    {
        SystemChannelTemplate template = BuildTemplate();
        Connection connection = BuildConnection(template);
        JobRunSyncSnapshot snapshot = new JobRunSyncSnapshot
        {
            ConnectionId = connection.Id,
            JobType = JobType.WbOrdersImport,
            LastStatus = JobStatus.Pending,
            ActiveStatus = JobStatus.Pending,
            LastAttemptAt = _time.Now.AddMinutes(-1),
        };

        SetupBasics(new List<Connection> { connection }, snapshots: new List<JobRunSyncSnapshot> { snapshot });
        SetupJobTypes("wildberries", JobType.WbOrdersImport);

        GetSyncStatusResponse result = await CreateHandler().Handle(new GetSyncStatusQuery(), CancellationToken.None);

        result.Streams.Should().ContainSingle().Which.State.Should().Be(SyncStreamStates.Pending);
    }

    [Fact]
    public async Task Handle_RunningRun_IsRunning()
    {
        SystemChannelTemplate template = BuildTemplate();
        Connection connection = BuildConnection(template);
        JobRunSyncSnapshot snapshot = new JobRunSyncSnapshot
        {
            ConnectionId = connection.Id,
            JobType = JobType.WbOrdersImport,
            LastStatus = JobStatus.Running,
            ActiveStatus = JobStatus.Running,
            LastAttemptAt = _time.Now.AddMinutes(-1),
        };

        SetupBasics(new List<Connection> { connection }, snapshots: new List<JobRunSyncSnapshot> { snapshot });
        SetupJobTypes("wildberries", JobType.WbOrdersImport);

        GetSyncStatusResponse result = await CreateHandler().Handle(new GetSyncStatusQuery(), CancellationToken.None);

        result.Streams.Should().ContainSingle().Which.State.Should().Be(SyncStreamStates.Running);
    }

    [Fact]
    public async Task Handle_ActiveRunAfterFailedRun_IsRunningInsteadOfFailed()
    {
        SystemChannelTemplate template = BuildTemplate();
        Connection connection = BuildConnection(template);
        JobRunSyncSnapshot snapshot = new JobRunSyncSnapshot
        {
            ConnectionId = connection.Id,
            JobType = JobType.WbOrdersImport,
            LastStatus = JobStatus.Failed,
            ActiveStatus = JobStatus.Running,
            LastAttemptAt = _time.Now.AddMinutes(-1),
            LastError = "boom",
        };

        SetupBasics(new List<Connection> { connection }, snapshots: new List<JobRunSyncSnapshot> { snapshot });
        SetupJobTypes("wildberries", JobType.WbOrdersImport);

        GetSyncStatusResponse result = await CreateHandler().Handle(new GetSyncStatusQuery(), CancellationToken.None);

        result.Streams.Should().ContainSingle().Which.State.Should().Be(SyncStreamStates.Running);
    }

    [Fact]
    public async Task Handle_StreamWithoutSchedule_IsNoScheduleInsteadOfStale()
    {
        SystemChannelTemplate template = BuildTemplate();
        Connection connection = BuildConnection(template);

        SetupBasics(new List<Connection> { connection });
        SetupJobTypes("wildberries", JobType.ProductsImport);

        SyncStreamDto stream = (await CreateHandler().Handle(new GetSyncStatusQuery(), CancellationToken.None))
            .Streams.Should().ContainSingle().Which;

        stream.State.Should().Be(SyncStreamStates.NoSchedule);
        stream.HasSchedule.Should().BeFalse();
        stream.NextRunAt.Should().BeNull();
    }

    [Fact]
    public async Task Handle_InactiveConnection_IsPausedAndHidesNextRun()
    {
        SystemChannelTemplate template = BuildTemplate();
        Connection connection = BuildConnection(template, ConnectionStatus.Inactive);
        JobSchedule schedule = new JobSchedule
        {
            Id = Guid.NewGuid(),
            ConnectionId = connection.Id,
            JobType = JobType.WbOrdersImport,
            CronExpression = "0 * * * *",
            IsEnabled = true,
            NextRunAt = _time.Now.AddMinutes(10),
        };

        SetupBasics(new List<Connection> { connection }, new List<JobSchedule> { schedule });
        SetupJobTypes("wildberries", JobType.WbOrdersImport);

        SyncStreamDto stream = (await CreateHandler().Handle(new GetSyncStatusQuery(), CancellationToken.None))
            .Streams.Should().ContainSingle().Which;

        stream.State.Should().Be(SyncStreamStates.Paused);
        stream.IsConnectionActive.Should().BeFalse();
        stream.NextRunAt.Should().BeNull();
    }

    [Fact]
    public async Task Handle_ScheduledStreamNeverSucceeded_IsStale()
    {
        SystemChannelTemplate template = BuildTemplate();
        Connection connection = BuildConnection(template);
        JobSchedule schedule = new JobSchedule
        {
            Id = Guid.NewGuid(),
            ConnectionId = connection.Id,
            JobType = JobType.WbOrdersImport,
            CronExpression = "0 * * * *",
            IsEnabled = true,
            NextRunAt = _time.Now.AddMinutes(5),
        };

        SetupBasics(new List<Connection> { connection }, new List<JobSchedule> { schedule });
        SetupJobTypes("wildberries", JobType.WbOrdersImport);

        GetSyncStatusResponse result = await CreateHandler().Handle(new GetSyncStatusQuery(), CancellationToken.None);

        result.Streams.Should().ContainSingle().Which.State.Should().Be(SyncStreamStates.Stale);
    }

    [Fact]
    public async Task Handle_SeveralHistoricalConnectionsOfSameTemplate_ShowsOnlyTheCurrentOne()
    {
        SystemChannelTemplate template = BuildTemplate();
        Connection historical = BuildConnection(template, ConnectionStatus.Inactive);
        historical.CreatedAt = _time.Now.AddDays(-40);
        Connection current = BuildConnection(template, ConnectionStatus.Active);
        current.CreatedAt = _time.Now.AddDays(-1);

        JobRunSyncSnapshot historicalSnapshot = new JobRunSyncSnapshot
        {
            ConnectionId = historical.Id,
            JobType = JobType.WbOrdersImport,
            LastStatus = JobStatus.Failed,
            LastAttemptAt = _time.Now.AddDays(-40),
        };
        JobRunSyncSnapshot currentSnapshot = new JobRunSyncSnapshot
        {
            ConnectionId = current.Id,
            JobType = JobType.WbOrdersImport,
            LastStatus = JobStatus.Success,
            LastAttemptAt = _time.Now.AddMinutes(-5),
            LastSuccessAt = _time.Now.AddMinutes(-5),
        };

        SetupBasics(
            new List<Connection> { historical, current },
            new List<JobSchedule>(),
            new List<JobRunSyncSnapshot> { historicalSnapshot, currentSnapshot });
        SetupJobTypes("wildberries", JobType.WbOrdersImport);

        GetSyncStatusResponse result = await CreateHandler().Handle(new GetSyncStatusQuery(), CancellationToken.None);

        SyncStreamDto stream = result.Streams.Should().ContainSingle().Which;
        stream.ConnectionId.Should().Be(current.Id);
        stream.State.Should().Be(SyncStreamStates.NoSchedule, "the historical connection's failed run must not leak into the current tab");
    }

    [Fact]
    public async Task Handle_ReadsSchedulesAndSnapshotsOnlyForCurrentConnections()
    {
        SystemChannelTemplate template = BuildTemplate();
        Connection historical = BuildConnection(template, ConnectionStatus.Inactive);
        historical.CreatedAt = _time.Now.AddDays(-40);
        Connection current = BuildConnection(template, ConnectionStatus.Active);
        current.CreatedAt = _time.Now.AddDays(-1);

        SetupBasics(new List<Connection> { historical, current });
        SetupJobTypes("wildberries", JobType.WbOrdersImport);

        await CreateHandler().Handle(new GetSyncStatusQuery(), CancellationToken.None);

        _schedules.Verify(
            s => s.GetByConnectionIdsAsync(
                It.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 1 && ids.Contains(current.Id)),
                It.IsAny<CancellationToken>()),
            Times.Once);
        _jobRuns.Verify(
            r => r.GetSyncSnapshotsAsync(
                It.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 1 && ids.Contains(current.Id)),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_ActiveConnectionWinsOverNewerInactiveOne()
    {
        SystemChannelTemplate template = BuildTemplate();
        Connection active = BuildConnection(template, ConnectionStatus.Active);
        active.CreatedAt = _time.Now.AddDays(-5);
        Connection inactive = BuildConnection(template, ConnectionStatus.Inactive);
        inactive.CreatedAt = _time.Now.AddDays(-1);

        SetupBasics(new List<Connection> { active, inactive });
        SetupJobTypes("wildberries", JobType.WbOrdersImport);

        GetSyncStatusResponse result = await CreateHandler().Handle(new GetSyncStatusQuery(), CancellationToken.None);

        result.Streams.Should().ContainSingle().Which.ConnectionId.Should().Be(active.Id);
    }

    [Fact]
    public async Task Handle_ManualStreamWithoutSchedule_IsSortedAfterHealthyScheduledStreams()
    {
        SystemChannelTemplate wb = BuildTemplate("wildberries", "Wildberries");
        SystemChannelTemplate ozon = BuildTemplate("ozon", "Ozon");
        Connection wbConnection = BuildConnection(wb);
        Connection ozonConnection = BuildConnection(ozon);

        JobSchedule ordersSchedule = new JobSchedule
        {
            Id = Guid.NewGuid(),
            ConnectionId = wbConnection.Id,
            JobType = JobType.WbOrdersImport,
            IsEnabled = true,
            NextRunAt = _time.Now.AddMinutes(10),
        };
        JobRunSyncSnapshot ordersSnapshot = new JobRunSyncSnapshot
        {
            ConnectionId = wbConnection.Id,
            JobType = JobType.WbOrdersImport,
            LastStatus = JobStatus.Success,
            LastAttemptAt = _time.Now.AddMinutes(-5),
            LastSuccessAt = _time.Now.AddMinutes(-5),
        };

        SetupBasics(
            new List<Connection> { ozonConnection, wbConnection },
            new List<JobSchedule> { ordersSchedule },
            new List<JobRunSyncSnapshot> { ordersSnapshot });
        SetupJobTypes("wildberries", JobType.WbOrdersImport);
        SetupJobTypes("ozon", JobType.OzonProductsImport);

        GetSyncStatusResponse result = await CreateHandler().Handle(new GetSyncStatusQuery(), CancellationToken.None);

        result.Streams.Should().HaveCount(2);
        result.Streams[0].State.Should().Be(SyncStreamStates.Ok);
        result.Streams[1].State.Should().Be(SyncStreamStates.NoSchedule);
    }

    [Fact]
    public async Task Handle_SortsFailedStreamsBeforeOk()
    {
        SystemChannelTemplate wb = BuildTemplate("wildberries", "Wildberries");
        SystemChannelTemplate ozon = BuildTemplate("ozon", "Ozon");
        Connection wbConnection = BuildConnection(wb);
        Connection ozonConnection = BuildConnection(ozon);

        JobRunSyncSnapshot failed = new JobRunSyncSnapshot
        {
            ConnectionId = ozonConnection.Id,
            JobType = JobType.OzonOrdersImportFbo,
            LastStatus = JobStatus.Failed,
            LastAttemptAt = _time.Now.AddMinutes(-30),
        };
        JobRunSyncSnapshot ok = new JobRunSyncSnapshot
        {
            ConnectionId = wbConnection.Id,
            JobType = JobType.WbOrdersImport,
            LastStatus = JobStatus.Success,
            LastAttemptAt = _time.Now.AddMinutes(-5),
            LastSuccessAt = _time.Now.AddMinutes(-5),
        };

        List<JobSchedule> schedules = new List<JobSchedule>
        {
            new JobSchedule
            {
                Id = Guid.NewGuid(),
                ConnectionId = ozonConnection.Id,
                JobType = JobType.OzonOrdersImportFbo,
                IsEnabled = true,
                NextRunAt = _time.Now.AddMinutes(10),
            },
            new JobSchedule
            {
                Id = Guid.NewGuid(),
                ConnectionId = wbConnection.Id,
                JobType = JobType.WbOrdersImport,
                IsEnabled = true,
                NextRunAt = _time.Now.AddMinutes(10),
            },
        };

        SetupBasics(
            new List<Connection> { wbConnection, ozonConnection },
            schedules,
            new List<JobRunSyncSnapshot> { ok, failed });
        SetupJobTypes("wildberries", JobType.WbOrdersImport);
        SetupJobTypes("ozon", JobType.OzonOrdersImportFbo);

        GetSyncStatusResponse result = await CreateHandler().Handle(new GetSyncStatusQuery(), CancellationToken.None);

        result.Streams.Should().HaveCount(2);
        result.Streams[0].State.Should().Be(SyncStreamStates.Failed);
        result.Streams[1].State.Should().Be(SyncStreamStates.Ok);
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        private readonly DateTimeOffset _now;

        public FixedTimeProvider(DateTimeOffset now)
        {
            _now = now;
        }

        public DateTimeOffset Now => _now;

        public override DateTimeOffset GetUtcNow()
        {
            return _now;
        }
    }
}
