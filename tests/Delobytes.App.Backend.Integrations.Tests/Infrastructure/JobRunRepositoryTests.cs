using Delobytes.App.Backend.Contracts.Interfaces;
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
/// Verifies JobRunRepository query and persistence behaviour: tenant-scoped reads for
/// the worker, cross-tenant reads for the watchdog, and the active-job check used to
/// enforce one Pending/Running job per (ConnectionId, JobType).
/// </summary>
public partial class JobRunRepositoryTests
{
    [Fact]
    public async Task CreateAsync_PersistsJobRun_AndReturnsIt()
    {
        DbContextOptions<IntegrationsDbContext> options = IntegrationsTestData.Options("jobrun-repo");
        Guid tenantId = Guid.NewGuid();
        Mock<ITenantContext> tenantMock = IntegrationsTestData.Tenant(tenantId);
        SystemChannelTemplate template = IntegrationsTestData.Template();
        Connection connection = IntegrationsTestData.Connection(template.Id);

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            ctx.SystemChannelTemplates.Add(template);
            ctx.Connections.Add(connection);
            await ctx.SaveChangesAsync();
        }

        Guid jobRunId;

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            JobRunRepository repository = new JobRunRepository(ctx);
            JobRun jobRun = IntegrationsTestData.JobRun(connection.Id, JobType.ProductsImport, JobStatus.Pending, DateTimeOffset.UtcNow);

            JobRun created = await repository.CreateAsync(jobRun, CancellationToken.None);

            created.Should().BeSameAs(jobRun);
            jobRunId = created.Id;
        }

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            JobRunRepository repository = new JobRunRepository(ctx);
            JobRun? persisted = await repository.GetByIdAsync(jobRunId, CancellationToken.None);

            persisted.Should().NotBeNull();
            persisted!.ConnectionId.Should().Be(connection.Id);
            persisted.Status.Should().Be(JobStatus.Pending);
        }
    }

    [Fact]
    public async Task HasActiveJobAsync_ReturnsTrue_ForPendingOrRunning_AndFalse_ForTerminalStatuses()
    {
        DbContextOptions<IntegrationsDbContext> options = IntegrationsTestData.Options("jobrun-repo");
        Guid tenantId = Guid.NewGuid();
        Mock<ITenantContext> tenantMock = IntegrationsTestData.Tenant(tenantId);
        SystemChannelTemplate template = IntegrationsTestData.Template();
        Connection connectionWithActiveJob = IntegrationsTestData.Connection(template.Id);
        Connection connectionWithTerminalJob = IntegrationsTestData.Connection(template.Id);

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            ctx.SystemChannelTemplates.Add(template);
            ctx.Connections.AddRange(connectionWithActiveJob, connectionWithTerminalJob);
            ctx.JobRuns.Add(IntegrationsTestData.JobRun(connectionWithActiveJob.Id, JobType.ProductsImport, JobStatus.Running, DateTimeOffset.UtcNow));
            ctx.JobRuns.Add(IntegrationsTestData.JobRun(connectionWithTerminalJob.Id, JobType.ProductsImport, JobStatus.Success, DateTimeOffset.UtcNow));
            await ctx.SaveChangesAsync();
        }

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            JobRunRepository repository = new JobRunRepository(ctx);

            bool hasActive = await repository.HasActiveJobAsync(connectionWithActiveJob.Id, JobType.ProductsImport, CancellationToken.None);
            bool hasTerminalOnly = await repository.HasActiveJobAsync(connectionWithTerminalJob.Id, JobType.ProductsImport, CancellationToken.None);

            hasActive.Should().BeTrue("a Running job blocks new ones for the same connection/type");
            hasTerminalOnly.Should().BeFalse("a Success job must not block a new import");
        }
    }

    [Fact]
    public async Task GetPendingJobsAsync_ReturnsOnlyPendingJobs_ForGivenTenant_OrderedByCreatedAt_RespectingLimit()
    {
        DbContextOptions<IntegrationsDbContext> options = IntegrationsTestData.Options("jobrun-repo");
        Guid tenantAId = Guid.NewGuid();
        Guid tenantBId = Guid.NewGuid();
        Mock<ITenantContext> tenantAMock = IntegrationsTestData.Tenant(tenantAId);
        Mock<ITenantContext> tenantBMock = IntegrationsTestData.Tenant(tenantBId);
        SystemChannelTemplate template = IntegrationsTestData.Template();

        Connection connectionA = IntegrationsTestData.Connection(template.Id);
        Connection connectionA2 = IntegrationsTestData.Connection(template.Id);
        Connection connectionB = IntegrationsTestData.Connection(template.Id);

        DateTimeOffset now = DateTimeOffset.UtcNow;

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantAMock.Object))
        {
            ctx.SystemChannelTemplates.Add(template);
            ctx.Connections.AddRange(connectionA, connectionA2);

            // Older Pending job for tenant A, created first.
            ctx.JobRuns.Add(IntegrationsTestData.JobRun(connectionA.Id, JobType.ProductsImport, JobStatus.Pending, now.AddMinutes(-10)));

            // Newer Pending job for tenant A.
            ctx.JobRuns.Add(IntegrationsTestData.JobRun(connectionA2.Id, JobType.ProductsImport, JobStatus.Pending, now.AddMinutes(-5)));

            // Running job for tenant A must be excluded.
            ctx.JobRuns.Add(IntegrationsTestData.JobRun(connectionA.Id, JobType.ProductsImport, JobStatus.Running, now.AddMinutes(-1)));
            await ctx.SaveChangesAsync();
        }

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantBMock.Object))
        {
            ctx.Connections.Add(connectionB);

            // Pending job for tenant B must never leak into tenant A's results.
            ctx.JobRuns.Add(IntegrationsTestData.JobRun(connectionB.Id, JobType.ProductsImport, JobStatus.Pending, now.AddMinutes(-20)));
            await ctx.SaveChangesAsync();
        }

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantAMock.Object))
        {
            JobRunRepository repository = new JobRunRepository(ctx);

            List<JobRun> pending = await repository.GetPendingJobsAsync(tenantAId, limit: 10, now, CancellationToken.None);

            pending.Should().HaveCount(2);
            pending[0].ConnectionId.Should().Be(connectionA.Id, "oldest Pending job must come first");
            pending[1].ConnectionId.Should().Be(connectionA2.Id);

            List<JobRun> limited = await repository.GetPendingJobsAsync(tenantAId, limit: 1, now, CancellationToken.None);
            limited.Should().HaveCount(1);
            limited[0].ConnectionId.Should().Be(connectionA.Id);
        }
    }

    [Fact]
    public async Task GetRunningJobsOlderThanAsync_ReturnsStuckJobs_AcrossAllTenants_IgnoringQueryFilter()
    {
        DbContextOptions<IntegrationsDbContext> options = IntegrationsTestData.Options("jobrun-repo");
        Guid tenantAId = Guid.NewGuid();
        Guid tenantBId = Guid.NewGuid();
        Mock<ITenantContext> tenantAMock = IntegrationsTestData.Tenant(tenantAId);
        Mock<ITenantContext> tenantBMock = IntegrationsTestData.Tenant(tenantBId);
        SystemChannelTemplate template = IntegrationsTestData.Template();

        Connection connectionA = IntegrationsTestData.Connection(template.Id);
        Connection connectionB = IntegrationsTestData.Connection(template.Id);

        DateTimeOffset now = DateTimeOffset.UtcNow;
        DateTimeOffset threshold = now.AddHours(-1);

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantAMock.Object))
        {
            ctx.SystemChannelTemplates.Add(template);
            ctx.Connections.Add(connectionA);

            // Stuck job for tenant A: started well before the threshold.
            JobRun stuckJob = IntegrationsTestData.JobRun(connectionA.Id, JobType.ProductsImport, JobStatus.Running, now.AddHours(-3));
            stuckJob.StartedAt = now.AddHours(-3);
            ctx.JobRuns.Add(stuckJob);

            // Fresh Running job, still within timeout, must be excluded.
            JobRun freshJob = IntegrationsTestData.JobRun(connectionA.Id, JobType.OzonOrdersImportFbo, JobStatus.Running, now.AddMinutes(-5));
            freshJob.StartedAt = now.AddMinutes(-5);
            ctx.JobRuns.Add(freshJob);

            await ctx.SaveChangesAsync();
        }

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantBMock.Object))
        {
            ctx.Connections.Add(connectionB);

            // Stuck job belonging to a different tenant must still be found by the watchdog.
            JobRun stuckJobTenantB = IntegrationsTestData.JobRun(connectionB.Id, JobType.ProductsImport, JobStatus.Running, now.AddHours(-2));
            stuckJobTenantB.StartedAt = now.AddHours(-2);
            ctx.JobRuns.Add(stuckJobTenantB);

            await ctx.SaveChangesAsync();
        }

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantAMock.Object))
        {
            JobRunRepository repository = new JobRunRepository(ctx);

            List<JobRun> stuckJobs = await repository.GetRunningJobsOlderThanAsync(threshold, CancellationToken.None);

            stuckJobs.Should().HaveCount(2, "the watchdog must see stuck Running jobs for every tenant");
            stuckJobs.Should().Contain(j => j.ConnectionId == connectionA.Id);
            stuckJobs.Should().Contain(j => j.ConnectionId == connectionB.Id);
        }
    }

    [Fact]
    public async Task GetPendingJobsOlderThanAsync_ReturnsOnlyStalePendingJobs_AcrossAllTenants()
    {
        DbContextOptions<IntegrationsDbContext> options = IntegrationsTestData.Options("jobrun-repo");
        Guid tenantAId = Guid.NewGuid();
        Guid tenantBId = Guid.NewGuid();
        Mock<ITenantContext> tenantAMock = IntegrationsTestData.Tenant(tenantAId);
        Mock<ITenantContext> tenantBMock = IntegrationsTestData.Tenant(tenantBId);
        SystemChannelTemplate template = IntegrationsTestData.Template();

        Connection connectionA = IntegrationsTestData.Connection(template.Id);
        Connection connectionB = IntegrationsTestData.Connection(template.Id);

        DateTimeOffset now = DateTimeOffset.UtcNow;
        DateTimeOffset createdBefore = now.AddMinutes(-120);

        Guid staleJobId;
        Guid freshJobId;

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantAMock.Object))
        {
            ctx.SystemChannelTemplates.Add(template);
            ctx.Connections.Add(connectionA);

            JobRun staleJob = IntegrationsTestData.JobRun(connectionA.Id, JobType.WbOrdersImport, JobStatus.Pending, now.AddHours(-11));
            ctx.JobRuns.Add(staleJob);

            JobRun freshJob = IntegrationsTestData.JobRun(connectionA.Id, JobType.ProductsImport, JobStatus.Pending, now.AddMinutes(-10));
            ctx.JobRuns.Add(freshJob);

            JobRun runningJob = IntegrationsTestData.JobRun(connectionA.Id, JobType.OzonOrdersImportFbo, JobStatus.Running, now.AddHours(-11));
            runningJob.StartedAt = now.AddHours(-11);
            ctx.JobRuns.Add(runningJob);

            ctx.JobRuns.Add(IntegrationsTestData.JobRun(connectionA.Id, JobType.WbFinanceReportImport, JobStatus.Success, now.AddHours(-11)));

            await ctx.SaveChangesAsync();

            staleJobId = staleJob.Id;
            freshJobId = freshJob.Id;
        }

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantBMock.Object))
        {
            ctx.Connections.Add(connectionB);

            // A never-dispatched Pending row of another tenant is the case the watchdog exists for.
            ctx.JobRuns.Add(IntegrationsTestData.JobRun(connectionB.Id, JobType.WbOrdersImport, JobStatus.Pending, now.AddHours(-12)));
            await ctx.SaveChangesAsync();
        }

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantAMock.Object))
        {
            JobRunRepository repository = new JobRunRepository(ctx);

            List<JobRun> stalePending = await repository.GetPendingJobsOlderThanAsync(
                createdBefore,
                now,
                CancellationToken.None);

            stalePending.Should().HaveCount(2, "the watchdog must see stale Pending rows for every tenant");
            stalePending.Should().Contain(j => j.Id == staleJobId);
            stalePending.Should().Contain(j => j.ConnectionId == connectionB.Id);
            stalePending.Should().OnlyContain(j => j.Status == JobStatus.Pending);
            stalePending.Select(j => j.Id).Should().NotContain(freshJobId);
        }
    }

    [Fact]
    public async Task GetPendingJobsOlderThanAsync_SkipsRowsDeferredToTheFuture_ButReturnsExpiredDeferrals()
    {
        DbContextOptions<IntegrationsDbContext> options = IntegrationsTestData.Options("jobrun-repo");
        Guid tenantId = Guid.NewGuid();
        Mock<ITenantContext> tenantMock = IntegrationsTestData.Tenant(tenantId);
        SystemChannelTemplate template = IntegrationsTestData.Template();
        Connection connection = IntegrationsTestData.Connection(template.Id);

        DateTimeOffset now = DateTimeOffset.UtcNow;
        DateTimeOffset createdBefore = now.AddMinutes(-120);

        Guid deferredJobId;
        Guid expiredDeferralJobId;

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            ctx.SystemChannelTemplates.Add(template);
            ctx.Connections.Add(connection);

            JobRun deferredJob = IntegrationsTestData.JobRun(connection.Id, JobType.WbOrdersImport, JobStatus.Pending, now.AddHours(-5));
            deferredJob.NotBefore = now.AddMinutes(30);
            ctx.JobRuns.Add(deferredJob);

            JobRun expiredDeferralJob = IntegrationsTestData.JobRun(connection.Id, JobType.WbFinanceReportImport, JobStatus.Pending, now.AddHours(-5));
            expiredDeferralJob.NotBefore = now.AddHours(-3);
            ctx.JobRuns.Add(expiredDeferralJob);

            await ctx.SaveChangesAsync();

            deferredJobId = deferredJob.Id;
            expiredDeferralJobId = expiredDeferralJob.Id;
        }

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            JobRunRepository repository = new JobRunRepository(ctx);

            List<JobRun> stalePending = await repository.GetPendingJobsOlderThanAsync(
                createdBefore,
                now,
                CancellationToken.None);

            stalePending.Select(j => j.Id).Should().Contain(
                expiredDeferralJobId,
                "a deferral that has already passed no longer explains a Pending row");
            stalePending.Select(j => j.Id).Should().NotContain(
                deferredJobId,
                "a run waiting on the rate limiter is not stuck");
        }
    }

    [Fact]
    public async Task GetPendingJobsOlderThanAsync_MeasuresTheWaitingPeriodFromTheDeferral_NotFromCreation()
    {
        DbContextOptions<IntegrationsDbContext> options = IntegrationsTestData.Options("jobrun-repo");
        Guid tenantId = Guid.NewGuid();
        Mock<ITenantContext> tenantMock = IntegrationsTestData.Tenant(tenantId);
        SystemChannelTemplate template = IntegrationsTestData.Template();
        Connection resumedConnection = IntegrationsTestData.Connection(template.Id);
        Connection abandonedConnection = IntegrationsTestData.Connection(template.Id);

        DateTimeOffset now = DateTimeOffset.UtcNow;
        DateTimeOffset createdBefore = now.AddMinutes(-120);

        Guid resumedJobId;
        Guid abandonedJobId;

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            ctx.SystemChannelTemplates.Add(template);
            ctx.Connections.Add(resumedConnection);
            ctx.Connections.Add(abandonedConnection);

            // Parked by the rate limiter for twelve hours and resumed five minutes ago: the run is
            // healthy even though its CreatedAt is far beyond the pending timeout.
            JobRun resumedJob = IntegrationsTestData.JobRun(
                resumedConnection.Id, JobType.WbFinanceReportImport, JobStatus.Pending, now.AddHours(-12));
            resumedJob.NotBefore = now.AddMinutes(-5);
            ctx.JobRuns.Add(resumedJob);

            // Its deferral expired three hours ago and nothing dispatched it since: stale.
            JobRun abandonedJob = IntegrationsTestData.JobRun(
                abandonedConnection.Id, JobType.WbFinanceReportImport, JobStatus.Pending, now.AddHours(-12));
            abandonedJob.NotBefore = now.AddHours(-3);
            ctx.JobRuns.Add(abandonedJob);

            await ctx.SaveChangesAsync();

            resumedJobId = resumedJob.Id;
            abandonedJobId = abandonedJob.Id;
        }

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            JobRunRepository repository = new JobRunRepository(ctx);

            List<JobRun> stalePending = await repository.GetPendingJobsOlderThanAsync(
                createdBefore,
                now,
                CancellationToken.None);

            stalePending.Select(j => j.Id).Should().NotContain(
                resumedJobId,
                "the waiting period of a deferred run starts when its deferral ends, not when it was created");
            stalePending.Select(j => j.Id).Should().Contain(
                abandonedJobId,
                "an expired deferral stops explaining the Pending row");
        }
    }

    [Fact]
    public async Task UpdateAsync_PersistsStatusTransition()
    {
        DbContextOptions<IntegrationsDbContext> options = IntegrationsTestData.Options("jobrun-repo");
        Guid tenantId = Guid.NewGuid();
        Mock<ITenantContext> tenantMock = IntegrationsTestData.Tenant(tenantId);
        SystemChannelTemplate template = IntegrationsTestData.Template();
        Connection connection = IntegrationsTestData.Connection(template.Id);
        JobRun jobRun = IntegrationsTestData.JobRun(connection.Id, JobType.ProductsImport, JobStatus.Pending, DateTimeOffset.UtcNow);

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            ctx.SystemChannelTemplates.Add(template);
            ctx.Connections.Add(connection);
            ctx.JobRuns.Add(jobRun);
            await ctx.SaveChangesAsync();
        }

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            JobRunRepository repository = new JobRunRepository(ctx);
            JobRun? loaded = await repository.GetByIdAsync(jobRun.Id, CancellationToken.None);
            loaded.Should().NotBeNull();

            loaded!.Status = JobStatus.Running;
            loaded.StartedAt = DateTimeOffset.UtcNow;

            await repository.UpdateAsync(loaded, CancellationToken.None);
        }

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            JobRun? reloaded = await ctx.JobRuns.FirstOrDefaultAsync(j => j.Id == jobRun.Id);

            reloaded.Should().NotBeNull();
            reloaded!.Status.Should().Be(JobStatus.Running);
            reloaded.StartedAt.Should().NotBeNull();
        }
    }

    [Fact]
    public async Task GetPagedAsync_NoFilters_ReturnsEveryJobOfCurrentTenant_NewestFirst()
    {
        DbContextOptions<IntegrationsDbContext> options = IntegrationsTestData.Options("jobrun-repo");
        Guid tenantId = Guid.NewGuid();
        Mock<ITenantContext> tenantMock = IntegrationsTestData.Tenant(tenantId);
        Mock<ITenantContext> otherTenantMock = IntegrationsTestData.Tenant(Guid.NewGuid());
        SystemChannelTemplate template = IntegrationsTestData.Template();
        Connection connection = IntegrationsTestData.Connection(template.Id);
        DateTimeOffset now = DateTimeOffset.UtcNow;

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            ctx.SystemChannelTemplates.Add(template);
            ctx.Connections.Add(connection);
            ctx.JobRuns.Add(IntegrationsTestData.JobRun(connection.Id, JobType.ProductsImport, JobStatus.Success, now.AddHours(-3)));
            ctx.JobRuns.Add(IntegrationsTestData.JobRun(connection.Id, JobType.WbOrdersImport, JobStatus.Failed, now.AddHours(-1)));
            await ctx.SaveChangesAsync();
        }

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, otherTenantMock.Object))
        {
            ctx.JobRuns.Add(IntegrationsTestData.JobRun(connection.Id, JobType.ProductsImport, JobStatus.Success, now));
            await ctx.SaveChangesAsync();
        }

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            JobRunRepository repository = new JobRunRepository(ctx);

            (int totalCount, List<JobRun> items) = await repository.GetPagedAsync(
                null, null, null, null, null, null, true, CancellationToken.None);

            totalCount.Should().Be(2, "the global tenant filter must exclude other tenants' rows");
            items.Should().HaveCount(2);
            items[0].CreatedAt.Should().BeAfter(items[1].CreatedAt, "newest jobs come first");
        }
    }

    [Fact]
    public async Task GetPagedAsync_TypeFilter_ExcludesOtherJobTypes()
    {
        DbContextOptions<IntegrationsDbContext> options = IntegrationsTestData.Options("jobrun-repo");
        Mock<ITenantContext> tenantMock = IntegrationsTestData.Tenant(Guid.NewGuid());
        SystemChannelTemplate template = IntegrationsTestData.Template();
        Connection connection = IntegrationsTestData.Connection(template.Id);
        DateTimeOffset now = DateTimeOffset.UtcNow;

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            ctx.SystemChannelTemplates.Add(template);
            ctx.Connections.Add(connection);
            ctx.JobRuns.Add(IntegrationsTestData.JobRun(connection.Id, JobType.ProductsImport, JobStatus.Success, now.AddMinutes(-10)));
            ctx.JobRuns.Add(IntegrationsTestData.JobRun(connection.Id, JobType.WbOrdersImport, JobStatus.Success, now.AddMinutes(-5)));
            await ctx.SaveChangesAsync();
        }

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            JobRunRepository repository = new JobRunRepository(ctx);

            (int totalCount, List<JobRun> items) = await repository.GetPagedAsync(
                new[] { JobType.WbOrdersImport }, null, null, null, null, null, true, CancellationToken.None);

            totalCount.Should().Be(1);
            items.Should().ContainSingle().Which.JobType.Should().Be(JobType.WbOrdersImport);
        }
    }

    [Fact]
    public async Task GetPagedAsync_ConnectionFilter_ExcludesOtherConnections()
    {
        DbContextOptions<IntegrationsDbContext> options = IntegrationsTestData.Options("jobrun-repo");
        Mock<ITenantContext> tenantMock = IntegrationsTestData.Tenant(Guid.NewGuid());
        SystemChannelTemplate template = IntegrationsTestData.Template();
        Connection first = IntegrationsTestData.Connection(template.Id);
        Connection second = IntegrationsTestData.Connection(template.Id);
        DateTimeOffset now = DateTimeOffset.UtcNow;

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            ctx.SystemChannelTemplates.Add(template);
            ctx.Connections.AddRange(first, second);
            ctx.JobRuns.Add(IntegrationsTestData.JobRun(first.Id, JobType.ProductsImport, JobStatus.Success, now.AddMinutes(-10)));
            ctx.JobRuns.Add(IntegrationsTestData.JobRun(second.Id, JobType.ProductsImport, JobStatus.Success, now.AddMinutes(-5)));
            await ctx.SaveChangesAsync();
        }

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            JobRunRepository repository = new JobRunRepository(ctx);

            (int totalCount, List<JobRun> items) = await repository.GetPagedAsync(
                null, second.Id, null, null, null, null, true, CancellationToken.None);

            totalCount.Should().Be(1);
            items.Should().ContainSingle().Which.ConnectionId.Should().Be(second.Id);
        }
    }

    [Fact]
    public async Task GetPagedAsync_StatusFilter_KeepsOnlyRequestedStatuses()
    {
        DbContextOptions<IntegrationsDbContext> options = IntegrationsTestData.Options("jobrun-repo");
        Mock<ITenantContext> tenantMock = IntegrationsTestData.Tenant(Guid.NewGuid());
        SystemChannelTemplate template = IntegrationsTestData.Template();
        Connection connection = IntegrationsTestData.Connection(template.Id);
        DateTimeOffset now = DateTimeOffset.UtcNow;

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            ctx.SystemChannelTemplates.Add(template);
            ctx.Connections.Add(connection);
            ctx.JobRuns.Add(IntegrationsTestData.JobRun(connection.Id, JobType.ProductsImport, JobStatus.Pending, now.AddMinutes(-30)));
            ctx.JobRuns.Add(IntegrationsTestData.JobRun(connection.Id, JobType.WbOrdersImport, JobStatus.Running, now.AddMinutes(-20)));
            ctx.JobRuns.Add(IntegrationsTestData.JobRun(connection.Id, JobType.ProductsImport, JobStatus.Success, now.AddMinutes(-10)));
            await ctx.SaveChangesAsync();
        }

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            JobRunRepository repository = new JobRunRepository(ctx);

            (int totalCount, List<JobRun> items) = await repository.GetPagedAsync(
                null,
                null,
                new[] { JobStatus.Pending, JobStatus.Running },
                null,
                null,
                null,
                true,
                CancellationToken.None);

            totalCount.Should().Be(2);
            items.Should().OnlyContain(j => j.Status == JobStatus.Pending || j.Status == JobStatus.Running);
        }
    }

    [Fact]
    public async Task GetPagedAsync_EmptyStatusArray_IsTreatedAsNoFilter()
    {
        DbContextOptions<IntegrationsDbContext> options = IntegrationsTestData.Options("jobrun-repo");
        Mock<ITenantContext> tenantMock = IntegrationsTestData.Tenant(Guid.NewGuid());
        SystemChannelTemplate template = IntegrationsTestData.Template();
        Connection connection = IntegrationsTestData.Connection(template.Id);
        DateTimeOffset now = DateTimeOffset.UtcNow;

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            ctx.SystemChannelTemplates.Add(template);
            ctx.Connections.Add(connection);
            ctx.JobRuns.Add(IntegrationsTestData.JobRun(connection.Id, JobType.ProductsImport, JobStatus.Success, now.AddMinutes(-10)));
            ctx.JobRuns.Add(IntegrationsTestData.JobRun(connection.Id, JobType.WbOrdersImport, JobStatus.Failed, now.AddMinutes(-5)));
            await ctx.SaveChangesAsync();
        }

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            JobRunRepository repository = new JobRunRepository(ctx);

            (int totalCount, List<JobRun> items) = await repository.GetPagedAsync(
                null, null, Array.Empty<JobStatus>(), null, null, null, true, CancellationToken.None);

            totalCount.Should().Be(2);
            items.Should().HaveCount(2);
        }
    }

    [Fact]
    public async Task GetPagedAsync_SkipAndTake_CountsBeforePaging()
    {
        DbContextOptions<IntegrationsDbContext> options = IntegrationsTestData.Options("jobrun-repo");
        Mock<ITenantContext> tenantMock = IntegrationsTestData.Tenant(Guid.NewGuid());
        SystemChannelTemplate template = IntegrationsTestData.Template();
        Connection connection = IntegrationsTestData.Connection(template.Id);
        DateTimeOffset now = DateTimeOffset.UtcNow;

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            ctx.SystemChannelTemplates.Add(template);
            ctx.Connections.Add(connection);

            for (int i = 0; i < 5; i++)
            {
                ctx.JobRuns.Add(IntegrationsTestData.JobRun(
                    connection.Id,
                    JobType.ProductsImport,
                    JobStatus.Success,
                    now.AddMinutes(-10 * (5 - i))));
            }

            await ctx.SaveChangesAsync();
        }

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            JobRunRepository repository = new JobRunRepository(ctx);

            (int totalCount, List<JobRun> page) = await repository.GetPagedAsync(
                null, null, null, 2, 2, null, true, CancellationToken.None);

            totalCount.Should().Be(5, "TotalCount ignores paging");
            page.Should().HaveCount(2);

            (int _, List<JobRun> firstPage) = await repository.GetPagedAsync(
                null, null, null, 0, 2, null, true, CancellationToken.None);

            page.Select(j => j.Id).Should().NotIntersectWith(firstPage.Select(j => j.Id));
            page[0].CreatedAt.Should().BeBefore(firstPage[0].CreatedAt);
        }
    }

    [Fact]
    public async Task GetPagedAsync_MultipleTypes_KeepsOnlyRequestedTypes()
    {
        DbContextOptions<IntegrationsDbContext> options = IntegrationsTestData.Options("jobrun-repo");
        Mock<ITenantContext> tenantMock = IntegrationsTestData.Tenant(Guid.NewGuid());
        SystemChannelTemplate template = IntegrationsTestData.Template();
        Connection connection = IntegrationsTestData.Connection(template.Id);
        DateTimeOffset now = DateTimeOffset.UtcNow;

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            ctx.SystemChannelTemplates.Add(template);
            ctx.Connections.Add(connection);
            ctx.JobRuns.Add(IntegrationsTestData.JobRun(connection.Id, JobType.ProductsImport, JobStatus.Success, now.AddMinutes(-30)));
            ctx.JobRuns.Add(IntegrationsTestData.JobRun(connection.Id, JobType.OzonProductsImport, JobStatus.Success, now.AddMinutes(-20)));
            ctx.JobRuns.Add(IntegrationsTestData.JobRun(connection.Id, JobType.WbOrdersImport, JobStatus.Success, now.AddMinutes(-10)));
            await ctx.SaveChangesAsync();
        }

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            JobRunRepository repository = new JobRunRepository(ctx);

            (int totalCount, List<JobRun> items) = await repository.GetPagedAsync(
                new[] { JobType.ProductsImport, JobType.OzonProductsImport },
                null,
                null,
                null,
                null,
                null,
                true,
                CancellationToken.None);

            totalCount.Should().Be(2);
            items.Should().OnlyContain(j =>
                j.JobType == JobType.ProductsImport || j.JobType == JobType.OzonProductsImport);
        }
    }



    [Fact]
    public async Task GetPendingJobsAsync_FiltersBeforeLimit_AndIncludesNullAndExactDeadline()
    {
        Guid tenantId = Guid.NewGuid();
        DateTimeOffset now = new DateTimeOffset(2026, 10, 21, 9, 0, 0, TimeSpan.Zero);
        using (IntegrationsDbContext context = new IntegrationsDbContext(IntegrationsTestData.Options("jobrun-repo"), IntegrationsTestData.Tenant(tenantId).Object))
        {
            Connection connection = IntegrationsTestData.Connection(Guid.NewGuid());
            context.Connections.Add(connection);
            JobRun future = IntegrationsTestData.JobRun(connection.Id, JobType.WbOrdersImport, JobStatus.Pending, now.AddHours(-4));
            future.NotBefore = now.AddTicks(1);
            JobRun immediate = IntegrationsTestData.JobRun(connection.Id, JobType.WbOrdersImport, JobStatus.Pending, now.AddHours(-3));
            JobRun due = IntegrationsTestData.JobRun(connection.Id, JobType.WbOrdersImport, JobStatus.Pending, now.AddHours(-2));
            due.NotBefore = now;
            JobRun past = IntegrationsTestData.JobRun(connection.Id, JobType.WbOrdersImport, JobStatus.Pending, now.AddHours(-1));
            past.NotBefore = now.AddTicks(-1);
            context.JobRuns.AddRange(future, immediate, due, past);
            context.JobRuns.Add(IntegrationsTestData.JobRun(connection.Id, JobType.WbOrdersImport, JobStatus.Running, now.AddHours(-5)));
            await context.SaveChangesAsync();
            context.ChangeTracker.Clear();
            JobRunRepository repository = new JobRunRepository(context);

            List<JobRun> limited = await repository.GetPendingJobsAsync(tenantId, 2, now, default);
            List<JobRun> all = await repository.GetPendingJobsAsync(tenantId, 10, now, default);

            limited.Should().HaveCount(2);
            limited[0].Id.Should().Be(immediate.Id);
            limited[1].Id.Should().Be(due.Id);
            all.Should().HaveCount(3);
            all.Should().NotContain(j => j.Id == future.Id);
            (await repository.HasActiveJobAsync(connection.Id, JobType.WbOrdersImport, default)).Should().BeTrue();
            (await repository.CountRunningJobsAsync(tenantId, default)).Should().Be(1);
        }
    }

    [Theory]
    [InlineData(JobStatus.Pending, true)]
    [InlineData(JobStatus.Running, false)]
    [InlineData(JobStatus.Success, false)]
    [InlineData(JobStatus.Failed, false)]
    [InlineData(JobStatus.Cancelled, false)]
    public async Task HasPendingJobAsync_FiltersStatusAndExcludesCurrent(JobStatus status, bool expected)
    {
        Guid tenantId = Guid.NewGuid();
        using (IntegrationsDbContext context = new IntegrationsDbContext(IntegrationsTestData.Options("jobrun-repo"), IntegrationsTestData.Tenant(tenantId).Object))
        {
            Connection connection = IntegrationsTestData.Connection(Guid.NewGuid());
            context.Connections.Add(connection);
            JobRun current = IntegrationsTestData.JobRun(connection.Id, JobType.WbOrdersImport, JobStatus.Pending, DateTimeOffset.UtcNow);
            JobRun other = IntegrationsTestData.JobRun(connection.Id, JobType.WbOrdersImport, status, DateTimeOffset.UtcNow);
            other.NotBefore = DateTimeOffset.UtcNow.AddHours(3);
            context.JobRuns.AddRange(current, other);
            await context.SaveChangesAsync();
            JobRunRepository repository = new JobRunRepository(context);

            (await repository.HasPendingJobAsync(connection.Id, JobType.WbOrdersImport, current.Id, default)).Should().Be(expected);
            (await repository.HasPendingJobAsync(Guid.NewGuid(), JobType.WbOrdersImport, current.Id, default)).Should().BeFalse();
            (await repository.HasPendingJobAsync(connection.Id, JobType.ProductsImport, current.Id, default)).Should().BeFalse();
            context.JobRuns.Remove(other);
            await context.SaveChangesAsync();
            (await repository.HasPendingJobAsync(connection.Id, JobType.WbOrdersImport, current.Id, default)).Should().BeFalse();
        }
    }

    [Fact]
    public async Task BackfillStateRepository_RoundTripsNullableCatchUpAndHandoverFields()
    {
        Guid tenantId = Guid.NewGuid();
        DateTimeOffset now = new DateTimeOffset(2026, 10, 21, 9, 0, 0, TimeSpan.Zero);
        using (IntegrationsDbContext context = new IntegrationsDbContext(IntegrationsTestData.Options("jobrun-repo"), IntegrationsTestData.Tenant(tenantId).Object))
        {
            Connection connection = IntegrationsTestData.Connection(Guid.NewGuid());
            context.Connections.Add(connection);
            await context.SaveChangesAsync();
            OrdersBackfillStateRepository repository = new OrdersBackfillStateRepository(context);
            OrdersBackfillState state = new OrdersBackfillState
            {
                ConnectionId = connection.Id,
                JobType = JobType.WbOrdersImport,
                OldestDayInScope = now.AddDays(-90),
                NextDayToFetch = now,
            };
            await repository.UpsertAsync(state, default);
            context.ChangeTracker.Clear();
            OrdersBackfillState initial = (await repository.GetAsync(connection.Id, JobType.WbOrdersImport, default))!;
            initial.CatchUpNextDay.Should().BeNull();
            initial.HandoverWatermark.Should().BeNull();
            initial.CatchUpNextDay = now;
            initial.HandoverWatermark = now.AddMinutes(-30);
            initial.IsCompleted = true;
            initial.CompletedAt = now;
            await repository.UpsertAsync(initial, default);
            context.ChangeTracker.Clear();
            OrdersBackfillState completed = (await repository.GetAsync(connection.Id, JobType.WbOrdersImport, default))!;
            completed.CatchUpNextDay.Should().Be(now);
            completed.HandoverWatermark.Should().Be(now.AddMinutes(-30));
            completed.IsCompleted.Should().BeTrue();
            completed.CompletedAt.Should().Be(now);
            (await context.OrdersBackfillStates.CountAsync()).Should().Be(1);
        }
    }

    [Fact]
    public void Model_DeferredAndCatchUpProperties_AreNullableAndHaveNoConfiguredDefault()
    {
        using (IntegrationsDbContext context = new IntegrationsDbContext(IntegrationsTestData.Options("jobrun-repo"), IntegrationsTestData.Tenant(Guid.NewGuid()).Object))
        {
            Microsoft.EntityFrameworkCore.Metadata.IProperty notBefore = context.Model.FindEntityType(typeof(JobRun))!.FindProperty(nameof(JobRun.NotBefore))!;
            Microsoft.EntityFrameworkCore.Metadata.IProperty catchUp = context.Model.FindEntityType(typeof(OrdersBackfillState))!.FindProperty(nameof(OrdersBackfillState.CatchUpNextDay))!;
            Microsoft.EntityFrameworkCore.Metadata.IProperty handover = context.Model.FindEntityType(typeof(OrdersBackfillState))!.FindProperty(nameof(OrdersBackfillState.HandoverWatermark))!;
            notBefore.IsNullable.Should().BeTrue();
            catchUp.IsNullable.Should().BeTrue();
            handover.IsNullable.Should().BeTrue();
            notBefore.FindAnnotation("Relational:DefaultValue").Should().BeNull();
            notBefore.FindAnnotation("Relational:DefaultValueSql").Should().BeNull();
        }
    }

    [Fact]
    public async Task DeferredPending_RoundTripsNotBefore_BlocksScheduleWithoutConsumingRunningSlot()
    {
        Guid tenantId = Guid.NewGuid();
        DateTimeOffset now = new DateTimeOffset(2026, 10, 21, 9, 0, 0, TimeSpan.Zero);
        using (IntegrationsDbContext context = new IntegrationsDbContext(IntegrationsTestData.Options("jobrun-repo"), IntegrationsTestData.Tenant(tenantId).Object))
        {
            Connection connection = IntegrationsTestData.Connection(Guid.NewGuid());
            context.Connections.Add(connection);
            JobRun run = IntegrationsTestData.JobRun(connection.Id, JobType.WbOrdersImport, JobStatus.Pending, now);
            run.NotBefore = now.AddHours(3);
            context.JobRuns.Add(run);
            await context.SaveChangesAsync();
            context.ChangeTracker.Clear();
            JobRunRepository repository = new JobRunRepository(context);

            (await repository.GetByIdAsync(run.Id, default))!.NotBefore.Should().Be(now.AddHours(3));
            (await repository.HasActiveJobAsync(connection.Id, JobType.WbOrdersImport, default)).Should().BeTrue();
            (await repository.CountRunningJobsAsync(tenantId, default)).Should().Be(0);
            (await repository.GetPendingJobsAsync(tenantId, 1, now, default)).Should().BeEmpty();
            (await repository.GetPendingJobsAsync(tenantId, 1, now.AddHours(3), default)).Should().ContainSingle();
        }
    }

    // ── HasActiveOzonOrdersJobAsync: the cross-schema gate the scheduler serialises on ─────────

    [Theory]
    [InlineData(JobType.OzonOrdersImportFbo, JobStatus.Running)]
    [InlineData(JobType.OzonOrdersImportFbo, JobStatus.Pending)]
    [InlineData(JobType.OzonOrdersImportFbs, JobStatus.Running)]
    [InlineData(JobType.OzonOrdersImportFbs, JobStatus.Pending)]
    public async Task HasActiveOzonOrdersJobAsync_ReturnsTrue_ForEitherSchemaInEitherActiveStatus(
        JobType existingJobType, JobStatus existingStatus)
    {
        Guid tenantId = Guid.NewGuid();
        using (IntegrationsDbContext context = new IntegrationsDbContext(IntegrationsTestData.Options("jobrun-repo"), IntegrationsTestData.Tenant(tenantId).Object))
        {
            Connection connection = IntegrationsTestData.Connection(Guid.NewGuid());
            context.Connections.Add(connection);
            context.JobRuns.Add(IntegrationsTestData.JobRun(connection.Id, existingJobType, existingStatus, DateTimeOffset.UtcNow));
            await context.SaveChangesAsync();
            JobRunRepository repository = new JobRunRepository(context);

            (await repository.HasActiveOzonOrdersJobAsync(connection.Id, default)).Should().BeTrue(
                "an active FBO job must block FBS and vice versa");
        }
    }

    [Fact]
    public async Task HasActiveOzonOrdersJobAsync_ReturnsTrue_WhenFboIsRunningAndTheFbsScheduleIsChecked()
    {
        // The exact case the scheduler relies on: FBO occupies the connection, so the FBS schedule
        // has to be skipped rather than creating a second JobRun on the same rate-limiter bucket.
        Guid tenantId = Guid.NewGuid();
        using (IntegrationsDbContext context = new IntegrationsDbContext(IntegrationsTestData.Options("jobrun-repo"), IntegrationsTestData.Tenant(tenantId).Object))
        {
            Connection connection = IntegrationsTestData.Connection(Guid.NewGuid());
            Connection otherConnection = IntegrationsTestData.Connection(Guid.NewGuid());
            context.Connections.AddRange(connection, otherConnection);
            context.JobRuns.Add(IntegrationsTestData.JobRun(connection.Id, JobType.OzonOrdersImportFbo, JobStatus.Running, DateTimeOffset.UtcNow));
            context.JobRuns.Add(IntegrationsTestData.JobRun(otherConnection.Id, JobType.OzonOrdersImportFbs, JobStatus.Running, DateTimeOffset.UtcNow));
            await context.SaveChangesAsync();
            JobRunRepository repository = new JobRunRepository(context);

            (await repository.HasActiveOzonOrdersJobAsync(connection.Id, default)).Should().BeTrue();
            (await repository.HasActiveJobAsync(connection.Id, JobType.OzonOrdersImportFbs, default)).Should().BeFalse(
                "the per-type check is what misses the collision; the cross-schema one is what catches it");
        }
    }

    [Theory]
    [InlineData(JobStatus.Success)]
    [InlineData(JobStatus.Failed)]
    [InlineData(JobStatus.Cancelled)]
    public async Task HasActiveOzonOrdersJobAsync_ReturnsFalse_ForTerminalStatuses(JobStatus status)
    {
        Guid tenantId = Guid.NewGuid();
        using (IntegrationsDbContext context = new IntegrationsDbContext(IntegrationsTestData.Options("jobrun-repo"), IntegrationsTestData.Tenant(tenantId).Object))
        {
            Connection connection = IntegrationsTestData.Connection(Guid.NewGuid());
            context.Connections.Add(connection);
            context.JobRuns.Add(IntegrationsTestData.JobRun(connection.Id, JobType.OzonOrdersImportFbo, status, DateTimeOffset.UtcNow));
            context.JobRuns.Add(IntegrationsTestData.JobRun(connection.Id, JobType.OzonOrdersImportFbs, status, DateTimeOffset.UtcNow));
            await context.SaveChangesAsync();
            JobRunRepository repository = new JobRunRepository(context);

            (await repository.HasActiveOzonOrdersJobAsync(connection.Id, default)).Should().BeFalse(
                "a finished run must not keep the connection locked");
        }
    }

    [Theory]
    [InlineData(JobType.WbOrdersImport)]
    [InlineData(JobType.ProductsImport)]
    public async Task HasActiveOzonOrdersJobAsync_IgnoresOtherJobTypes(JobType jobType)
    {
        Guid tenantId = Guid.NewGuid();
        using (IntegrationsDbContext context = new IntegrationsDbContext(IntegrationsTestData.Options("jobrun-repo"), IntegrationsTestData.Tenant(tenantId).Object))
        {
            Connection connection = IntegrationsTestData.Connection(Guid.NewGuid());
            context.Connections.Add(connection);
            context.JobRuns.Add(IntegrationsTestData.JobRun(connection.Id, jobType, JobStatus.Running, DateTimeOffset.UtcNow));
            await context.SaveChangesAsync();
            JobRunRepository repository = new JobRunRepository(context);

            (await repository.HasActiveOzonOrdersJobAsync(connection.Id, default)).Should().BeFalse(
                "only the two Ozon orders schemas share the FBO/FBS collision this gate exists for");
            (await repository.HasActiveJobAsync(connection.Id, jobType, default)).Should().BeTrue();
        }
    }

    [Fact]
    public async Task HasActiveOzonOrdersJobAsync_IsScopedToOneConnection()
    {
        Guid tenantId = Guid.NewGuid();
        using (IntegrationsDbContext context = new IntegrationsDbContext(IntegrationsTestData.Options("jobrun-repo"), IntegrationsTestData.Tenant(tenantId).Object))
        {
            Connection busy = IntegrationsTestData.Connection(Guid.NewGuid());
            Connection idle = IntegrationsTestData.Connection(Guid.NewGuid());
            context.Connections.AddRange(busy, idle);
            context.JobRuns.Add(IntegrationsTestData.JobRun(busy.Id, JobType.OzonOrdersImportFbs, JobStatus.Running, DateTimeOffset.UtcNow));
            await context.SaveChangesAsync();
            JobRunRepository repository = new JobRunRepository(context);

            (await repository.HasActiveOzonOrdersJobAsync(idle.Id, default)).Should().BeFalse(
                "sequential execution is enforced per connection, not across a tenant's Ozon connections");
            (await repository.HasActiveOzonOrdersJobAsync(Guid.NewGuid(), default)).Should().BeFalse();
        }
    }

    // ── Running-only dispatch gate and atomic claim ─────────────────────────────────

    [Theory]
    [InlineData(JobType.OzonOrdersImportFbo, JobStatus.Running, true)]
    [InlineData(JobType.OzonOrdersImportFbs, JobStatus.Running, true)]
    [InlineData(JobType.OzonOrdersImportFbo, JobStatus.Pending, false)]
    [InlineData(JobType.OzonOrdersImportFbs, JobStatus.Pending, false)]
    [InlineData(JobType.WbOrdersImport, JobStatus.Running, false)]
    public async Task HasRunningOzonOrdersJobAsync_ReportsOnlyRunningOzonOrdersRuns(
        JobType jobType, JobStatus status, bool expected)
    {
        Guid tenantId = Guid.NewGuid();
        using (IntegrationsDbContext context = new IntegrationsDbContext(IntegrationsTestData.Options("jobrun-repo"), IntegrationsTestData.Tenant(tenantId).Object))
        {
            Connection connection = IntegrationsTestData.Connection(Guid.NewGuid());
            context.Connections.Add(connection);
            context.JobRuns.Add(IntegrationsTestData.JobRun(connection.Id, jobType, status, DateTimeOffset.UtcNow));
            await context.SaveChangesAsync();
            JobRunRepository repository = new JobRunRepository(context);

            (await repository.HasRunningOzonOrdersJobAsync(connection.Id, default)).Should().Be(expected);
        }
    }

    [Fact]
    public async Task TryStartPendingAsync_ClaimsPendingRun_SetsRunningAndClearsNotBefore()
    {
        Guid tenantId = Guid.NewGuid();
        DateTimeOffset now = new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);
        DateTimeOffset startedAt = now.AddMinutes(1);
        JobRun run;
        DbContextOptions<IntegrationsDbContext> options = IntegrationsTestData.Options("jobrun-repo");

        using (IntegrationsDbContext context = new IntegrationsDbContext(options, IntegrationsTestData.Tenant(tenantId).Object))
        {
            Connection connection = IntegrationsTestData.Connection(Guid.NewGuid());
            context.Connections.Add(connection);
            run = IntegrationsTestData.JobRun(connection.Id, JobType.WbFinanceReportImport, JobStatus.Pending, now);
            run.NotBefore = now.AddMinutes(5);
            context.JobRuns.Add(run);
            await context.SaveChangesAsync();
        }

        using (IntegrationsDbContext context = new IntegrationsDbContext(options, IntegrationsTestData.Tenant(tenantId).Object))
        {
            JobRunRepository repository = new JobRunRepository(context);

            bool claimed = await repository.TryStartPendingAsync(run.Id, startedAt, CancellationToken.None);

            claimed.Should().BeTrue();
        }

        using (IntegrationsDbContext context = new IntegrationsDbContext(options, IntegrationsTestData.Tenant(tenantId).Object))
        {
            JobRun? persisted = await context.JobRuns.FirstAsync(j => j.Id == run.Id, CancellationToken.None);

            persisted.Status.Should().Be(JobStatus.Running);
            persisted.StartedAt.Should().Be(startedAt);
            persisted.NotBefore.Should().BeNull();
        }
    }

    [Theory]
    [InlineData(JobStatus.Running)]
    [InlineData(JobStatus.Success)]
    [InlineData(JobStatus.Failed)]
    [InlineData(JobStatus.Cancelled)]
    public async Task TryStartPendingAsync_WhenRunIsNotPending_ReturnsFalse(JobStatus status)
    {
        Guid tenantId = Guid.NewGuid();
        DbContextOptions<IntegrationsDbContext> options = IntegrationsTestData.Options("jobrun-repo");
        JobRun run;

        using (IntegrationsDbContext context = new IntegrationsDbContext(options, IntegrationsTestData.Tenant(tenantId).Object))
        {
            Connection connection = IntegrationsTestData.Connection(Guid.NewGuid());
            context.Connections.Add(connection);
            run = IntegrationsTestData.JobRun(connection.Id, JobType.WbOrdersImport, status, DateTimeOffset.UtcNow);
            context.JobRuns.Add(run);
            await context.SaveChangesAsync();
        }

        using (IntegrationsDbContext context = new IntegrationsDbContext(options, IntegrationsTestData.Tenant(tenantId).Object))
        {
            JobRunRepository repository = new JobRunRepository(context);

            bool claimed = await repository.TryStartPendingAsync(run.Id, DateTimeOffset.UtcNow, CancellationToken.None);

            claimed.Should().BeFalse();
        }
    }

    [Fact]
    public async Task RevertStartAsync_ReturnsClaimedRunToPending()
    {
        Guid tenantId = Guid.NewGuid();
        DateTimeOffset now = new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);
        DbContextOptions<IntegrationsDbContext> options = IntegrationsTestData.Options("jobrun-repo");
        JobRun run;

        using (IntegrationsDbContext context = new IntegrationsDbContext(options, IntegrationsTestData.Tenant(tenantId).Object))
        {
            Connection connection = IntegrationsTestData.Connection(Guid.NewGuid());
            context.Connections.Add(connection);
            run = IntegrationsTestData.JobRun(connection.Id, JobType.WbOrdersImport, JobStatus.Running, now);
            run.StartedAt = now;
            run.NotBefore = now;
            context.JobRuns.Add(run);
            await context.SaveChangesAsync();
        }

        using (IntegrationsDbContext context = new IntegrationsDbContext(options, IntegrationsTestData.Tenant(tenantId).Object))
        {
            JobRunRepository repository = new JobRunRepository(context);

            await repository.RevertStartAsync(run.Id, CancellationToken.None);
        }

        using (IntegrationsDbContext context = new IntegrationsDbContext(options, IntegrationsTestData.Tenant(tenantId).Object))
        {
            JobRun? persisted = await context.JobRuns.FirstAsync(j => j.Id == run.Id, CancellationToken.None);

            persisted.Status.Should().Be(JobStatus.Pending);
            persisted.StartedAt.Should().BeNull();
            persisted.NotBefore.Should().BeNull();
        }
    }
}
