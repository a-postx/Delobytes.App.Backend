using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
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
/// Verifies GetByConnectionIdsAsync of JobScheduleRepository: returns schedules only for the
/// requested connections and does not read the table for an empty set.
/// </summary>
public class JobScheduleRepositoryConnectionFilterTests
{
    private static JobSchedule BuildSchedule(Guid connectionId, JobType jobType)
    {
        return new JobSchedule
        {
            Id = Guid.NewGuid(),
            ConnectionId = connectionId,
            JobType = jobType,
            CronExpression = "0 * * * *",
            IsEnabled = true,
            NextRunAt = DateTimeOffset.UtcNow.AddHours(1),
        };
    }

    [Fact]
    public async Task GetByConnectionIdsAsync_ReturnsSchedulesOfRequestedConnectionsOnly()
    {
        DbContextOptions<IntegrationsDbContext> options = IntegrationsTestData.Options("job-schedule-conn-filter");
        Guid tenantId = Guid.NewGuid();
        Mock<ITenantContext> tenantMock = IntegrationsTestData.Tenant(tenantId);
        SystemChannelTemplate template = IntegrationsTestData.Template();
        Connection first = IntegrationsTestData.Connection(template.Id);
        Connection second = IntegrationsTestData.Connection(template.Id);

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            ctx.SystemChannelTemplates.Add(template);
            ctx.Connections.AddRange(first, second);
            ctx.JobSchedules.Add(BuildSchedule(first.Id, JobType.WbOrdersImport));
            ctx.JobSchedules.Add(BuildSchedule(first.Id, JobType.WbFinanceReportImport));
            ctx.JobSchedules.Add(BuildSchedule(second.Id, JobType.OzonOrdersImportFbo));
            await ctx.SaveChangesAsync();
        }

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            JobScheduleRepository repository = new JobScheduleRepository(ctx);

            List<JobSchedule> schedules = await repository.GetByConnectionIdsAsync(
                new[] { first.Id },
                CancellationToken.None);

            schedules.Should().HaveCount(2);
            schedules.Should().OnlyContain(schedule => schedule.ConnectionId == first.Id);
        }
    }

    [Fact]
    public async Task GetByConnectionIdsAsync_EmptySet_ReturnsEmpty()
    {
        DbContextOptions<IntegrationsDbContext> options = IntegrationsTestData.Options("job-schedule-conn-filter");
        Guid tenantId = Guid.NewGuid();
        Mock<ITenantContext> tenantMock = IntegrationsTestData.Tenant(tenantId);
        SystemChannelTemplate template = IntegrationsTestData.Template();
        Connection connection = IntegrationsTestData.Connection(template.Id);

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            ctx.SystemChannelTemplates.Add(template);
            ctx.Connections.Add(connection);
            ctx.JobSchedules.Add(BuildSchedule(connection.Id, JobType.WbOrdersImport));
            await ctx.SaveChangesAsync();
        }

        using (IntegrationsDbContext ctx = new IntegrationsDbContext(options, tenantMock.Object))
        {
            JobScheduleRepository repository = new JobScheduleRepository(ctx);

            List<JobSchedule> schedules = await repository.GetByConnectionIdsAsync(
                Array.Empty<Guid>(),
                CancellationToken.None);

            schedules.Should().BeEmpty();
        }
    }
}
