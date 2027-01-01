using Delobytes.App.Backend.Finance.Application.Models;
using Delobytes.App.Backend.Finance.Domain.Entities;
using Delobytes.App.Backend.Finance.Domain.Enums;
using Delobytes.App.Backend.Finance.Infrastructure.Persistence;
using Delobytes.App.Backend.Finance.Infrastructure.Persistence.Stores;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Domain.Enums;
using Delobytes.App.Backend.Integrations.Infrastructure.Persistence;
using Delobytes.App.Backend.Integrations.Infrastructure.Persistence.Repositories;
using Delobytes.App.Backend.Postgres.Tests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Delobytes.App.Backend.Postgres.Tests;

/// <summary>
/// Set-based writes (<c>ExecuteUpdateAsync</c>/<c>ExecuteDeleteAsync</c>) are relational-only and
/// never run in the InMemory unit suite. These tests execute the real statements on PostgreSQL and
/// check the resulting rows, including the unique-violation retry path.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class ExecuteUpdateDeleteTests : PostgresTestBase
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    public ExecuteUpdateDeleteTests(PostgresFixture fixture)
        : base(fixture)
    {
    }

    [Fact]
    public async Task OrderLineCostStore_BatchUpsertWritesOnlyNewerRows()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        Guid tenantId = Guid.NewGuid();
        Guid updatedLineId = Guid.NewGuid();
        Guid insertedLineId = Guid.NewGuid();

        OrderLineCost older = NewCost(updatedLineId, Now, totalCost: 100m);
        OrderLineCost newer = NewCost(updatedLineId, Now.AddMinutes(1), totalCost: 250m);
        OrderLineCost stale = NewCost(updatedLineId, Now, totalCost: 999m);
        OrderLineCost inserted = NewCost(insertedLineId, Now, totalCost: 70m);

        await using (FinanceDbContext context = PostgresContextFactory.Finance(ConnectionString, tenantId))
        {
            OrderLineCostStore store = new(context, new TestTenantContext(tenantId));

            (await store.UpsertNewerAsync(new[] { older }, cancellationToken)).Should().Equal(updatedLineId);

            IReadOnlyList<Guid> accepted = await store.UpsertNewerAsync(
                new[] { stale, newer, inserted },
                cancellationToken);

            accepted.Should().BeEquivalentTo(new[] { updatedLineId, insertedLineId });
        }

        await using FinanceDbContext verify = PostgresContextFactory.Finance(ConnectionString, tenantId);
        OrderLineCost stored = await verify.OrderLineCosts
            .AsNoTracking()
            .SingleAsync(cost => cost.OrderLineId == updatedLineId, cancellationToken);
        OrderLineCost created = await verify.OrderLineCosts
            .AsNoTracking()
            .SingleAsync(cost => cost.OrderLineId == insertedLineId, cancellationToken);

        stored.TotalCost.Should().Be(250m);
        stored.ResolvedAt.Should().Be(newer.ResolvedAt);
        stored.Status.Should().Be(newer.Status);
        stored.WarningTypes.Should().Equal(newer.WarningTypes);
        created.TotalCost.Should().Be(70m);
    }

    [Fact]
    public async Task OrderLineCostStore_BatchUpsertIgnoresEqualAndStale()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        Guid tenantId = Guid.NewGuid();
        Guid orderLineId = Guid.NewGuid();

        OrderLineCost storedCost = NewCost(orderLineId, Now, totalCost: 100m);
        OrderLineCost equal = NewCost(orderLineId, Now, totalCost: 999m);
        OrderLineCost stale = NewCost(orderLineId, Now.AddMinutes(-1), totalCost: 888m);

        await using (FinanceDbContext context = PostgresContextFactory.Finance(ConnectionString, tenantId))
        {
            OrderLineCostStore store = new(context, new TestTenantContext(tenantId));

            (await store.UpsertNewerAsync(new[] { storedCost }, cancellationToken)).Should().Equal(orderLineId);
            (await store.UpsertNewerAsync(new[] { equal, stale }, cancellationToken)).Should().BeEmpty();
        }

        await using FinanceDbContext verify = PostgresContextFactory.Finance(ConnectionString, tenantId);
        OrderLineCost stored = await verify.OrderLineCosts
            .AsNoTracking()
            .SingleAsync(cost => cost.OrderLineId == orderLineId, cancellationToken);

        stored.TotalCost.Should().Be(100m);
        stored.ResolvedAt.Should().Be(Now);
    }

    [Fact]
    public async Task PnlJournalStore_SupersedeUpdatesOnlyCurrentRows()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        Guid tenantId = Guid.NewGuid();
        Guid channelId = Guid.NewGuid();

        PnlEntry oldEntry = NewEntry(channelId, "entry-1");
        PnlEntry replacement = NewEntry(channelId, "entry-2");

        await using (FinanceDbContext seed = PostgresContextFactory.Finance(ConnectionString, tenantId))
        {
            seed.PnlEntries.AddRange(oldEntry, replacement);
            await seed.SaveChangesAsync(cancellationToken);
        }

        DateTimeOffset supersededAt = Now.AddHours(1);

        await using (FinanceDbContext context = PostgresContextFactory.Finance(ConnectionString, tenantId))
        {
            PnlJournalStore store = new(context);
            await store.SupersedeAsync(
                new[] { new SupersedeInstruction(oldEntry.Id, replacement.Id, supersededAt) },
                cancellationToken);

            await store.SupersedeAsync(
                new[] { new SupersedeInstruction(oldEntry.Id, Guid.NewGuid(), supersededAt.AddHours(1)) },
                cancellationToken);
        }

        await using FinanceDbContext verify = PostgresContextFactory.Finance(ConnectionString, tenantId);
        List<PnlEntry> entries = await verify.PnlEntries.AsNoTracking().ToListAsync(cancellationToken);

        PnlEntry storedOld = entries.Single(entry => entry.Id == oldEntry.Id);
        storedOld.SupersededByEntryId.Should().Be(replacement.Id);
        storedOld.SupersededAt.Should().Be(supersededAt);

        PnlEntry storedReplacement = entries.Single(entry => entry.Id == replacement.Id);
        storedReplacement.SupersededByEntryId.Should().BeNull();
        storedReplacement.SupersededAt.Should().BeNull();
    }

    [Fact]
    public async Task RawApiResponseRepository_DeleteOlderThanRemovesRowsOfEveryTenant()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        Guid tenantA = Guid.NewGuid();
        Guid tenantB = Guid.NewGuid();
        Guid jobRunId = Guid.NewGuid();
        Guid oldA = Guid.NewGuid();
        Guid newA = Guid.NewGuid();
        Guid oldB = Guid.NewGuid();

        await using (IntegrationsDbContext seedA = PostgresContextFactory.Integrations(ConnectionString, tenantA))
        {
            Guid templateId = Guid.NewGuid();
            Guid connectionId = Guid.NewGuid();

            seedA.SystemChannelTemplates.Add(new SystemChannelTemplate
            {
                Id = templateId,
                Code = "test-" + tenantA.ToString("N"),
                DisplayName = "Test channel",
                ApiBaseUrl = "https://suppliers-api.wildberries.ru",
                ApiVersion = "v1",
                IsActive = true,
                CreatedAt = Now,
            });

            seedA.Connections.Add(new Connection
            {
                Id = connectionId,
                ChannelId = Guid.NewGuid(),
                SystemChannelTemplateId = templateId,
                Name = "Connection",
                ApiKey = "key",
                Status = ConnectionStatus.Active,
                CreatedAt = Now,
            });

            seedA.JobRuns.Add(new JobRun
            {
                Id = jobRunId,
                ConnectionId = connectionId,
                JobType = JobType.ProductsImport,
                Status = JobStatus.Pending,
                CreatedAt = Now,
            });

            seedA.RawApiResponses.Add(NewRawResponse(oldA, jobRunId, Now.AddDays(-10)));
            seedA.RawApiResponses.Add(NewRawResponse(newA, jobRunId, Now));
            await seedA.SaveChangesAsync(cancellationToken);
        }

        await using (IntegrationsDbContext seedB = PostgresContextFactory.Integrations(ConnectionString, tenantB))
        {
            seedB.RawApiResponses.Add(NewRawResponse(oldB, jobRunId, Now.AddDays(-10)));
            await seedB.SaveChangesAsync(cancellationToken);
        }

        await using (IntegrationsDbContext context = PostgresContextFactory.Integrations(ConnectionString, tenantA))
        {
            RawApiResponseRepository repository = new(context);
            int deleted = await repository.DeleteOlderThanAsync(Now.AddDays(-1), cancellationToken);
            deleted.Should().Be(2);
        }

        await using IntegrationsDbContext verifyA = PostgresContextFactory.Integrations(ConnectionString, tenantA);
        (await verifyA.RawApiResponses.AsNoTracking().Select(r => r.Id).ToListAsync(cancellationToken))
            .Should().Equal(newA);

        await using IntegrationsDbContext verifyB = PostgresContextFactory.Integrations(ConnectionString, tenantB);
        (await verifyB.RawApiResponses.AsNoTracking().CountAsync(cancellationToken)).Should().Be(0);
    }

    private static OrderLineCost NewCost(Guid orderLineId, DateTimeOffset resolvedAt, decimal totalCost)
    {
        return new OrderLineCost
        {
            OrderLineId = orderLineId,
            Status = OrderLineCostStatus.Resolved,
            ProductId = Guid.NewGuid(),
            AsOfDate = new DateOnly(2026, 12, 24),
            Quantity = 2,
            UnitMaterialCost = 50m,
            UnitTotalCost = totalCost,
            TotalCost = totalCost,
            IsComplete = true,
            WarningTypes = new List<string> { "LogisticsEstimate" },
            ResolvedAt = resolvedAt,
            CreatedAt = resolvedAt,
            UpdatedAt = resolvedAt,
        };
    }

    private static PnlEntry NewEntry(Guid channelId, string externalEntryId)
    {
        return new PnlEntry
        {
            Id = Guid.NewGuid(),
            Source = PnlSource.WbReport,
            ReportInstanceKey = "report:2026-12-24",
            ExternalEntryId = externalEntryId,
            ChannelId = channelId,
            ExternalLineId = "line-1",
            ExternalProductId = "product-1",
            Kind = PnlEntryKind.Component,
            Type = PnlEntryType.Sale,
            Amount = 100m,
            Direction = PnlEntryDirection.Income,
            Currency = "RUB",
            DocumentDate = new DateOnly(2026, 12, 24),
            PeriodFrom = new DateOnly(2026, 12, 18),
            PeriodTo = new DateOnly(2026, 12, 24),
            ImportedAt = Now,
            CreatedAt = Now,
        };
    }

    private static RawApiResponse NewRawResponse(Guid id, Guid jobRunId, DateTimeOffset receivedAt)
    {
        return new RawApiResponse
        {
            Id = id,
            JobRunId = jobRunId,
            Endpoint = "/api/v1/supplier/orders",
            RequestPayload = "{}",
            ResponsePayload = "{}",
            HttpStatusCode = 200,
            ReceivedAt = receivedAt,
        };
    }
}
