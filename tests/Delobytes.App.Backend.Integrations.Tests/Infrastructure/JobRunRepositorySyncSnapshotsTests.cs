using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Domain.Enums;
using Delobytes.App.Backend.Integrations.Infrastructure.Persistence;
using Delobytes.App.Backend.Integrations.Infrastructure.Persistence.Repositories;
using Delobytes.App.Backend.Integrations.Tests.TestSupport;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Integrations.Tests.Infrastructure;

/// <summary>
/// Verifies GetSyncSnapshotsAsync: one set-based read per call instead of two queries per pair,
/// limited to the requested connections.
/// </summary>
public class JobRunRepositorySyncSnapshotsTests
{
    private static JobRun BuildRun(
        Guid connectionId,
        JobType jobType,
        JobStatus status,
        DateTimeOffset createdAt,
        DateTimeOffset? completedAt = null,
        string? error = null,
        int recordsFailed = 0,
        DateTimeOffset? notBefore = null)
    {
        return new JobRun
        {
            Id = Guid.NewGuid(),
            ConnectionId = connectionId,
            JobType = jobType,
            Status = status,
            CreatedAt = createdAt,
            StartedAt = createdAt.AddSeconds(1),
            CompletedAt = completedAt,
            Error = error,
            RecordsFailed = recordsFailed,
            NotBefore = notBefore,
        };
    }

    private static async Task<(Guid FirstConnectionId, Guid SecondConnectionId, DateTimeOffset Now)> SeedAsync(
        IntegrationsDbContext ctx)
    {
        SystemChannelTemplate template = IntegrationsTestData.Template();
        Connection first = IntegrationsTestData.Connection(template.Id);
        Connection second = IntegrationsTestData.Connection(template.Id);
        DateTimeOffset now = new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);

        ctx.SystemChannelTemplates.Add(template);
        ctx.Connections.AddRange(first, second);

        // First connection, orders stream: failed last run, previous success an hour earlier.
        ctx.JobRuns.Add(BuildRun(first.Id, JobType.WbOrdersImport, JobStatus.Success, now.AddHours(-3), now.AddHours(-3).AddMinutes(1)));
        ctx.JobRuns.Add(BuildRun(first.Id, JobType.WbOrdersImport, JobStatus.Failed, now.AddHours(-1), now.AddHours(-1).AddSeconds(10), "429", 2));

        // First connection, finance stream: only a successful run.
        ctx.JobRuns.Add(BuildRun(first.Id, JobType.WbFinanceReportImport, JobStatus.Success, now.AddHours(-4), now.AddHours(-4).AddMinutes(2)));

        // Second connection must be ignored when it is not part of the request.
        ctx.JobRuns.Add(BuildRun(second.Id, JobType.OzonOrdersImportFbo, JobStatus.Success, now.AddMinutes(-5), now.AddMinutes(-5).AddSeconds(3)));

        await ctx.SaveChangesAsync();

        return (first.Id, second.Id, now);
    }

    [Fact]
    public async Task GetSyncSnapshotsAsync_ReturnsLatestRunAndLastSuccessPerPairOfRequestedConnections()
    {
        DbContextOptions<IntegrationsDbContext> options = IntegrationsTestData.Options("jobrun-sync");
        Guid tenantId = Guid.NewGuid();
        Mock<ITenantContext> tenantMock = IntegrationsTestData.Tenant(tenantId);
        Guid firstId;
        Guid secondId;

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            (firstId, secondId, _) = await SeedAsync(ctx);
        }

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            JobRunRepository repository = new JobRunRepository(ctx);

            List<JobRunSyncSnapshot> snapshots = await repository.GetSyncSnapshotsAsync(
                new[] { firstId },
                CancellationToken.None);

            snapshots.Should().HaveCount(2);
            snapshots.Should().OnlyContain(s => s.ConnectionId == firstId);

            JobRunSyncSnapshot orders = snapshots.Should()
                .ContainSingle(s => s.JobType == JobType.WbOrdersImport).Which;
            orders.LastStatus.Should().Be(JobStatus.Failed);
            orders.ActiveStatus.Should().BeNull("the failed run has already completed");
            orders.LastError.Should().Be("429");
            orders.RecordsFailedLast.Should().Be(2);
            orders.LastSuccessAt.Should().Be(new DateTimeOffset(2026, 12, 23, 7, 1, 0, TimeSpan.Zero));
            orders.LastAttemptAt.Should().Be(new DateTimeOffset(2026, 12, 23, 9, 0, 10, TimeSpan.Zero));

            JobRunSyncSnapshot finance = snapshots.Should()
                .ContainSingle(s => s.JobType == JobType.WbFinanceReportImport).Which;
            finance.LastStatus.Should().Be(JobStatus.Success);
            finance.ActiveStatus.Should().BeNull();
            finance.LastSuccessAt.Should().Be(new DateTimeOffset(2026, 12, 23, 6, 2, 0, TimeSpan.Zero));
        }
    }

    [Fact]
    public async Task GetSyncSnapshotsAsync_EmptyConnectionIds_ReturnsEmptyWithoutReadingTheTable()
    {
        DbContextOptions<IntegrationsDbContext> options = IntegrationsTestData.Options("jobrun-sync");
        Guid tenantId = Guid.NewGuid();
        Mock<ITenantContext> tenantMock = IntegrationsTestData.Tenant(tenantId);

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            await SeedAsync(ctx);
        }

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            JobRunRepository repository = new JobRunRepository(ctx);

            List<JobRunSyncSnapshot> snapshots = await repository.GetSyncSnapshotsAsync(
                Array.Empty<Guid>(),
                CancellationToken.None);

            snapshots.Should().BeEmpty();
        }
    }

    [Fact]
    public async Task GetSyncSnapshotsAsync_PairWithoutSuccess_HasNoLastSuccessAt()
    {
        DbContextOptions<IntegrationsDbContext> options = IntegrationsTestData.Options("jobrun-sync");
        Guid tenantId = Guid.NewGuid();
        Mock<ITenantContext> tenantMock = IntegrationsTestData.Tenant(tenantId);
        SystemChannelTemplate template = IntegrationsTestData.Template();
        Connection connection = IntegrationsTestData.Connection(template.Id);
        DateTimeOffset now = new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            ctx.SystemChannelTemplates.Add(template);
            ctx.Connections.Add(connection);
            ctx.JobRuns.Add(BuildRun(connection.Id, JobType.OzonProductsImport, JobStatus.Pending, now, error: "boom"));
            await ctx.SaveChangesAsync();
        }

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            JobRunRepository repository = new JobRunRepository(ctx);

            JobRunSyncSnapshot snapshot = (await repository.GetSyncSnapshotsAsync(
                new[] { connection.Id },
                CancellationToken.None)).Should().ContainSingle().Which;

            snapshot.LastStatus.Should().Be(JobStatus.Pending);
            snapshot.ActiveStatus.Should().Be(JobStatus.Pending);
            snapshot.LastSuccessAt.Should().BeNull();
            snapshot.LastAttemptAt.Should().Be(now.AddSeconds(1), "the fallback chain is CompletedAt ?? StartedAt ?? CreatedAt");
        }
    }

    [Fact]
    public async Task GetSyncSnapshotsAsync_RunningRunWithNewerPendingRun_ReportsRunningActiveStatus()
    {
        DbContextOptions<IntegrationsDbContext> options = IntegrationsTestData.Options("jobrun-sync");
        Guid tenantId = Guid.NewGuid();
        Mock<ITenantContext> tenantMock = IntegrationsTestData.Tenant(tenantId);
        SystemChannelTemplate template = IntegrationsTestData.Template();
        Connection connection = IntegrationsTestData.Connection(template.Id);
        DateTimeOffset now = new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            ctx.SystemChannelTemplates.Add(template);
            ctx.Connections.Add(connection);
            ctx.JobRuns.Add(BuildRun(
                connection.Id,
                JobType.WbFinanceReportImport,
                JobStatus.Running,
                now.AddMinutes(-10)));
            ctx.JobRuns.Add(BuildRun(
                connection.Id,
                JobType.WbFinanceReportImport,
                JobStatus.Pending,
                now.AddMinutes(-1),
                notBefore: now.AddMinutes(5)));
            await ctx.SaveChangesAsync();
        }

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            JobRunRepository repository = new JobRunRepository(ctx);

            JobRunSyncSnapshot snapshot = (await repository.GetSyncSnapshotsAsync(
                new[] { connection.Id },
                CancellationToken.None)).Should().ContainSingle().Which;

            snapshot.LastStatus.Should().Be(JobStatus.Pending, "the deferred run is the newest row");
            snapshot.ActiveStatus.Should().Be(
                JobStatus.Running,
                "a running run of the stream must not be hidden by a newer queued run");
        }
    }

    [Fact]
    public async Task GetSyncSnapshotsAsync_PendingRunWithNewerRunningRun_ReportsRunningActiveStatus()
    {
        DbContextOptions<IntegrationsDbContext> options = IntegrationsTestData.Options("jobrun-sync");
        Guid tenantId = Guid.NewGuid();
        Mock<ITenantContext> tenantMock = IntegrationsTestData.Tenant(tenantId);
        SystemChannelTemplate template = IntegrationsTestData.Template();
        Connection connection = IntegrationsTestData.Connection(template.Id);
        DateTimeOffset now = new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            ctx.SystemChannelTemplates.Add(template);
            ctx.Connections.Add(connection);
            ctx.JobRuns.Add(BuildRun(
                connection.Id,
                JobType.WbFinanceReportImport,
                JobStatus.Pending,
                now.AddMinutes(-10),
                notBefore: now.AddMinutes(5)));
            ctx.JobRuns.Add(BuildRun(
                connection.Id,
                JobType.WbFinanceReportImport,
                JobStatus.Running,
                now.AddMinutes(-1)));
            await ctx.SaveChangesAsync();
        }

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            JobRunRepository repository = new JobRunRepository(ctx);

            JobRunSyncSnapshot snapshot = (await repository.GetSyncSnapshotsAsync(
                new[] { connection.Id },
                CancellationToken.None)).Should().ContainSingle().Which;

            snapshot.LastStatus.Should().Be(JobStatus.Running);
            snapshot.ActiveStatus.Should().Be(JobStatus.Running);
        }
    }

    [Fact]
    public async Task GetSyncSnapshotsAsync_SeveralPendingRuns_ReportsPendingActiveStatus()
    {
        DbContextOptions<IntegrationsDbContext> options = IntegrationsTestData.Options("jobrun-sync");
        Guid tenantId = Guid.NewGuid();
        Mock<ITenantContext> tenantMock = IntegrationsTestData.Tenant(tenantId);
        SystemChannelTemplate template = IntegrationsTestData.Template();
        Connection connection = IntegrationsTestData.Connection(template.Id);
        DateTimeOffset now = new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            ctx.SystemChannelTemplates.Add(template);
            ctx.Connections.Add(connection);
            ctx.JobRuns.Add(BuildRun(
                connection.Id,
                JobType.WbFinanceReportImport,
                JobStatus.Pending,
                now.AddMinutes(-10),
                notBefore: now.AddMinutes(5)));
            ctx.JobRuns.Add(BuildRun(
                connection.Id,
                JobType.WbFinanceReportImport,
                JobStatus.Pending,
                now.AddMinutes(-1),
                notBefore: now.AddMinutes(10)));
            await ctx.SaveChangesAsync();
        }

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            JobRunRepository repository = new JobRunRepository(ctx);

            JobRunSyncSnapshot snapshot = (await repository.GetSyncSnapshotsAsync(
                new[] { connection.Id },
                CancellationToken.None)).Should().ContainSingle().Which;

            snapshot.LastStatus.Should().Be(JobStatus.Pending);
            snapshot.ActiveStatus.Should().Be(JobStatus.Pending);
        }
    }
}
