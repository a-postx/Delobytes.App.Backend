using Delobytes.App.Backend.Finance.Application.ReadModels;
using Delobytes.App.Backend.Finance.Domain.Entities;
using Delobytes.App.Backend.Finance.Domain.Enums;
using Delobytes.App.Backend.Finance.Infrastructure.Persistence;
using Delobytes.App.Backend.Finance.Infrastructure.Persistence.Stores;
using Delobytes.App.Backend.Postgres.Tests.Infrastructure;
using FluentAssertions;
using Xunit;

namespace Delobytes.App.Backend.Postgres.Tests;

/// <summary>
/// Product-level penalties on real PostgreSQL: the SQL representative query must choose one
/// deterministic order line per channel product.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class PnlReadStoreProductAdjustmentsTests : PostgresTestBase
{
    private static readonly DateTimeOffset Now = new(2026, 3, 1, 0, 0, 0, TimeSpan.Zero);

    public PnlReadStoreProductAdjustmentsTests(PostgresFixture fixture)
        : base(fixture)
    {
    }

    [Fact]
    public async Task GetProductAdjustmentsAsync_SelectsNewestLinkedRepresentativeOnPostgres()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        Guid tenantId = Guid.NewGuid();
        Guid channelId = Guid.NewGuid();
        Guid productId = Guid.NewGuid();
        Guid selectedChannelProductId = Guid.NewGuid();
        Guid unlinkedOrderLine = Guid.Parse("00000021-0000-0000-0000-000000000021");
        Guid newestLinkedOrderLine = Guid.Parse("00000022-0000-0000-0000-000000000022");
        Guid earlierLinkedOrderLine = Guid.Parse("00000023-0000-0000-0000-000000000023");

        await using (FinanceDbContext context = PostgresContextFactory.Finance(ConnectionString, tenantId))
        {
            OrderLineRef unlinked = Reference(unlinkedOrderLine, channelId, "sku-link", Now.AddDays(2));
            unlinked.ProductId = null;
            unlinked.ChannelProductId = Guid.NewGuid();

            OrderLineRef newestLinked = Reference(newestLinkedOrderLine, channelId, "sku-link", Now.AddDays(1));
            newestLinked.ProductId = productId;
            newestLinked.ChannelProductId = selectedChannelProductId;

            OrderLineRef earlierLinked = Reference(earlierLinkedOrderLine, channelId, "sku-link", Now);
            earlierLinked.ProductId = productId;
            earlierLinked.ChannelProductId = Guid.NewGuid();

            context.OrderLineRefs.AddRange(unlinked, newestLinked, earlierLinked);
            context.PnlEntries.Add(new PnlEntry
            {
                Id = Guid.NewGuid(),
                Source = PnlSource.WbReport,
                ReportInstanceKey = "1:2026-03-01",
                ExternalEntryId = "rrd-penalty",
                ChannelId = channelId,
                ExternalLineId = "missing-line",
                ExternalProductId = "sku-link",
                Kind = PnlEntryKind.Component,
                Type = PnlEntryType.Penalty,
                Amount = 100m,
                Direction = PnlEntryDirection.Expense,
                Currency = "RUB",
                DocumentDate = new DateOnly(2026, 3, 1),
                PeriodFrom = new DateOnly(2026, 3, 1),
                PeriodTo = new DateOnly(2026, 3, 1),
                ImportedAt = Now,
                CreatedAt = Now,
            });
            await context.SaveChangesAsync(cancellationToken);
        }

        await using (FinanceDbContext queryContext = PostgresContextFactory.Finance(ConnectionString, tenantId))
        {
            PnlReadStore store = new PnlReadStore(queryContext, new TestTenantContext(tenantId));

            IReadOnlyList<PnlProductAdjustment> adjustments = await store.GetProductAdjustmentsAsync(
                new PnlLineFilter { ChannelId = channelId },
                cancellationToken);

            PnlProductAdjustment adjustment = adjustments.Should().ContainSingle().Subject;
            adjustment.ProductId.Should().Be(productId);
            adjustment.ChannelProductId.Should().Be(selectedChannelProductId);
            adjustment.PenaltyAmount.Should().Be(-100m);
        }
    }

    private static OrderLineRef Reference(
        Guid orderLineId,
        Guid channelId,
        string externalProductId,
        DateTimeOffset updatedAt)
    {
        return new OrderLineRef
        {
            OrderLineId = orderLineId,
            OrderId = Guid.NewGuid(),
            ChannelId = channelId,
            ExternalOrderId = "order-" + orderLineId,
            ExternalLineId = "line-" + orderLineId,
            ExternalProductId = externalProductId,
            Quantity = 1,
            OrderDate = Now,
            Currency = "RUB",
            UpdatedAt = updatedAt,
        };
    }
}
