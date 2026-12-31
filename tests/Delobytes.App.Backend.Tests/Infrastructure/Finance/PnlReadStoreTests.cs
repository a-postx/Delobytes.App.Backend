using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Finance.Application.ReadModels;
using Delobytes.App.Backend.Finance.Domain.Entities;
using Delobytes.App.Backend.Finance.Domain.Enums;
using Delobytes.App.Backend.Finance.Infrastructure.Persistence;
using Delobytes.App.Backend.Finance.Infrastructure.Persistence.Stores;
using FluentAssertions;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Moq;

namespace Delobytes.App.Backend.Tests.Infrastructure.Finance;

/// <summary>
/// Behaviour of the P&amp;L read store against real DbContexts: the joins, the filters, the keyset
/// pages and the currency diagnostic must agree with each other.
/// </summary>
public class PnlReadStoreTests
{
    private static readonly Guid TenantId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid OtherTenantId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid ChannelId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid OtherChannelId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid ProductId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");

    private static readonly DateOnly Day1 = new(2026, 3, 1);
    private static readonly DateOnly Day2 = new(2026, 3, 2);
    private static readonly DateOnly Day3 = new(2026, 3, 3);

    [Fact]
    public async Task GetLinesAsync_PagesThroughEveryRowOnce()
    {
        string database = NewDatabaseName();
        Guid[] orderLines = await SeedLinesAsync(database);

        using FinanceDbContext context = CreateContext(database, TenantId);
        PnlReadStore store = new PnlReadStore(context, CreateTenantContext(TenantId));

        PnlLineSort sort = new PnlLineSort { Key = PnlLineSortKey.Date, Descending = false };

        PnlLinePage first = await store.GetLinesAsync("RUB", new PnlLineFilter(), sort, 2, null, CancellationToken.None);

        first.Rows.Should().HaveCount(2);
        first.NextToken.Should().NotBeNull();

        PnlLinePage second = await store.GetLinesAsync(
            "RUB", new PnlLineFilter(), sort, 2, PnlLineCursor.Parse(first.NextToken, sort), CancellationToken.None);

        second.Rows.Should().HaveCount(1);
        second.NextToken.Should().BeNull();

        first.Rows.Select(r => r.OrderLineId)
            .Concat(second.Rows.Select(r => r.OrderLineId))
            .Should().Equal(orderLines);
    }

    [Fact]
    public async Task GetLinesAsync_DefaultOrder_PutsTheNewestPeriodFirst()
    {
        string database = NewDatabaseName();
        await SeedLinesAsync(database);

        using FinanceDbContext context = CreateContext(database, TenantId);
        PnlReadStore store = new PnlReadStore(context, CreateTenantContext(TenantId));

        PnlLinePage page = await store.GetLinesAsync(
            "RUB", new PnlLineFilter(), PnlLineSort.Default, 100, null, CancellationToken.None);

        // A line list is a history: an unsorted page over random identifiers was unreadable.
        page.Rows.Select(row => row.PeriodDate).Should().BeInDescendingOrder();
        page.Rows.Should().HaveCount(3);
    }

    [Fact]
    public async Task GetLinesAsync_OrderedByMargin_KeepsUnknownMarginsLast()
    {
        string database = NewDatabaseName();
        Guid knownLine = Guid.Parse("00000031-0000-0000-0000-000000000031");
        Guid noCostLine = Guid.Parse("00000032-0000-0000-0000-000000000032");
        Guid incompleteCostLine = Guid.Parse("00000033-0000-0000-0000-000000000033");

        using (FinanceDbContext seed = CreateContext(database, TenantId))
        {
            // The identifiers are fixed: the tiebreak inside the unknown block is the line
            // identifier, so a random one would make the expected order random too.
            seed.PnlLines.AddRange(
                Line(Guid.Parse("00000071-0000-0000-0000-000000000071"), knownLine, "RUB", Day1, netRevenue: 90m, productionCost: 40m, productionCostIsComplete: true),
                Line(Guid.Parse("00000072-0000-0000-0000-000000000072"), noCostLine, "RUB", Day2),
                Line(Guid.Parse("00000073-0000-0000-0000-000000000073"), incompleteCostLine, "RUB", Day3, netRevenue: 90m, productionCost: 10m, productionCostIsComplete: false));
            seed.OrderLineRefs.AddRange(
                Reference(knownLine, ChannelId),
                Reference(noCostLine, ChannelId),
                Reference(incompleteCostLine, ChannelId));

            await seed.SaveChangesAsync();
        }

        using FinanceDbContext context = CreateContext(database, TenantId);
        PnlReadStore store = new PnlReadStore(context, CreateTenantContext(TenantId));

        PnlLineSort sort = new PnlLineSort { Key = PnlLineSortKey.Margin, Descending = true };

        PnlLinePage page = await store.GetLinesAsync("RUB", new PnlLineFilter(), sort, 100, null, CancellationToken.None);

        // The known margin leads the page and the two unknown ones follow, whatever the provider
        // thinks of nulls: an opened report must not be a list of "margin unknown".
        page.Rows.Select(row => row.OrderLineId).Should().Equal(knownLine, noCostLine, incompleteCostLine);
    }

    [Fact]
    public async Task GetLinesAsync_MarginCursor_PagesWithoutRepeatingOrSkipping()
    {
        string database = NewDatabaseName();

        using (FinanceDbContext seed = CreateContext(database, TenantId))
        {
            Guid[] orderLines =
            {
                Guid.Parse("00000041-0000-0000-0000-000000000041"),
                Guid.Parse("00000042-0000-0000-0000-000000000042"),
                Guid.Parse("00000043-0000-0000-0000-000000000043"),
                Guid.Parse("00000044-0000-0000-0000-000000000044"),
            };

            decimal[] margins = { 50m, 10m, 10m, 0m };

            for (int index = 0; index < orderLines.Length; index++)
            {
                seed.PnlLines.Add(Line(
                    Guid.NewGuid(),
                    orderLines[index],
                    "RUB",
                    Day1,
                    netRevenue: 90m,
                    productionCost: 90m - margins[index],
                    productionCostIsComplete: true));

                seed.OrderLineRefs.Add(Reference(orderLines[index], ChannelId));
            }

            // A line without a cost fact is the unknown block at the end of the page.
            Guid unknownLine = Guid.Parse("00000045-0000-0000-0000-000000000045");
            seed.PnlLines.Add(Line(Guid.NewGuid(), unknownLine, "RUB", Day1));
            seed.OrderLineRefs.Add(Reference(unknownLine, ChannelId));

            await seed.SaveChangesAsync();
        }

        using FinanceDbContext context = CreateContext(database, TenantId);
        PnlReadStore store = new PnlReadStore(context, CreateTenantContext(TenantId));

        PnlLineSort sort = new PnlLineSort { Key = PnlLineSortKey.Margin, Descending = true };

        List<Guid> visited = new();
        string? token = null;

        do
        {
            PnlLinePage page = await store.GetLinesAsync(
                "RUB", new PnlLineFilter(), sort, 2, PnlLineCursor.Parse(token, sort), CancellationToken.None);

            visited.AddRange(page.Rows.Select(row => row.OrderLineId));
            token = page.NextToken;
        }
        while (token != null);

        // One pass over the whole page: a repeated margin and an unknown one must not make a row
        // appear twice or disappear between pages.
        visited.Should().HaveCount(5);
        visited.Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task GetLinesAsync_MarginAmount_MatchesTheCalculator()
    {
        string database = NewDatabaseName();

        using (FinanceDbContext seed = CreateContext(database, TenantId))
        {
            Guid soldWithCompleteCost = Guid.Parse("00000051-0000-0000-0000-000000000051");
            Guid soldWithIncompleteCost = Guid.Parse("00000052-0000-0000-0000-000000000052");
            Guid neverSold = Guid.Parse("00000053-0000-0000-0000-000000000053");

            seed.PnlLines.AddRange(
                Line(Guid.NewGuid(), soldWithCompleteCost, "RUB", Day1, netRevenue: 120m, productionCost: 45m, productionCostIsComplete: true),
                Line(Guid.NewGuid(), soldWithIncompleteCost, "RUB", Day1, netRevenue: 120m, productionCost: 45m, productionCostIsComplete: false),
                Line(Guid.NewGuid(), neverSold, "RUB", null, netRevenue: -53.84m));
            seed.OrderLineRefs.AddRange(
                Reference(soldWithCompleteCost, ChannelId),
                Reference(soldWithIncompleteCost, ChannelId),
                Reference(neverSold, ChannelId));

            await seed.SaveChangesAsync();
        }

        using FinanceDbContext context = CreateContext(database, TenantId);
        PnlReadStore store = new PnlReadStore(context, CreateTenantContext(TenantId));

        PnlLinePage page = await store.GetLinesAsync(
            "RUB", new PnlLineFilter(), PnlLineSort.Default, 100, null, CancellationToken.None);

        // The ordering key repeats the margin rule in SQL; it must not drift from the one the view
        // reports, otherwise a page is sorted by a figure it does not show.
        foreach (PnlLineRow row in page.Rows)
        {
            int soldUnits = row.SaleDate.HasValue ? Math.Max(0, row.Quantity - row.ReturnedQuantity) : 0;

            row.MarginAmount.Should().Be(
                PnlTaxCalculator.LineMargin(
                    row.NetRevenueAmount,
                    row.ProductionCostAmount,
                    row.ProductionCostIsComplete,
                    soldUnits > 0));
        }
    }

    [Fact]
    public async Task GetLinesAsync_ExactPageSize_HasNoEmptyTrailingPage()
    {
        string database = NewDatabaseName();
        await SeedLinesAsync(database);

        using FinanceDbContext context = CreateContext(database, TenantId);
        PnlReadStore store = new PnlReadStore(context, CreateTenantContext(TenantId));

        PnlLinePage page = await store.GetLinesAsync("RUB", new PnlLineFilter(), PnlLineSort.Default, 3, null, CancellationToken.None);

        page.Rows.Should().HaveCount(3);
        page.NextToken.Should().BeNull();
    }

    [Fact]
    public async Task GetLinesAsync_FiltersByChannel()
    {
        string database = NewDatabaseName();
        await SeedLinesAsync(database);

        using FinanceDbContext context = CreateContext(database, TenantId);
        PnlReadStore store = new PnlReadStore(context, CreateTenantContext(TenantId));

        PnlLinePage page = await store.GetLinesAsync(
            "RUB", new PnlLineFilter { ChannelId = ChannelId }, PnlLineSort.Default, 100, null, CancellationToken.None);

        page.Rows.Should().HaveCount(2);
        page.Rows.Should().OnlyContain(r => r.ChannelId == ChannelId);
    }

    [Fact]
    public async Task GetLinesAsync_FiltersByProductAndDropsLinesWithoutCost()
    {
        string database = NewDatabaseName();
        await SeedLinesAsync(database);

        using FinanceDbContext context = CreateContext(database, TenantId);
        PnlReadStore store = new PnlReadStore(context, CreateTenantContext(TenantId));

        PnlLinePage page = await store.GetLinesAsync(
            "RUB", new PnlLineFilter { ProductId = ProductId }, PnlLineSort.Default, 100, null, CancellationToken.None);

        page.Rows.Should().HaveCount(1);
        page.Rows[0].ProductId.Should().Be(ProductId);
        page.Rows[0].CostStatus.Should().Be(OrderLineCostStatus.Resolved);
    }

    [Fact]
    public async Task GetLinesAsync_UnresolvedCost_LeavesProductIdNullAndKeepsChannelProductId()
    {
        string database = NewDatabaseName();
        Guid orderLineId = Guid.Parse("00000005-0000-0000-0000-000000000005");
        Guid channelProductId = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");

        using (FinanceDbContext seed = CreateContext(database, TenantId))
        {
            seed.PnlLines.Add(Line(Guid.NewGuid(), orderLineId, "RUB", Day1));
            seed.OrderLineRefs.Add(Reference(orderLineId, ChannelId, channelProductId));
            seed.OrderLineCosts.Add(UnresolvedCost(orderLineId));

            await seed.SaveChangesAsync();
        }

        using FinanceDbContext context = CreateContext(database, TenantId);
        PnlReadStore store = new PnlReadStore(context, CreateTenantContext(TenantId));

        PnlLinePage page = await store.GetLinesAsync("RUB", new PnlLineFilter(), PnlLineSort.Default, 100, null, CancellationToken.None);

        PnlLineRow row = page.Rows.Single(r => r.OrderLineId == orderLineId);

        // The channel product is not a product: substituting it would hide the line from the
        // diagnostics and put it into a group no catalogue product can be joined to.
        row.ProductId.Should().BeNull();
        row.ChannelProductId.Should().Be(channelProductId);
        row.CostStatus.Should().Be(OrderLineCostStatus.ProductNotLinked);
    }

    [Fact]
    public async Task GetLinesAsync_WithoutCostFact_LeavesProductIdNullAndKeepsChannelProductId()
    {
        string database = NewDatabaseName();
        Guid orderLineId = Guid.Parse("00000008-0000-0000-0000-000000000008");
        Guid channelProductId = Guid.Parse("abababab-abab-abab-abab-abababababab");

        using (FinanceDbContext seed = CreateContext(database, TenantId))
        {
            seed.PnlLines.Add(Line(Guid.NewGuid(), orderLineId, "RUB", Day1));
            seed.OrderLineRefs.Add(Reference(orderLineId, ChannelId, channelProductId));

            await seed.SaveChangesAsync();
        }

        using FinanceDbContext context = CreateContext(database, TenantId);
        PnlReadStore store = new PnlReadStore(context, CreateTenantContext(TenantId));

        PnlLinePage page = await store.GetLinesAsync("RUB", new PnlLineFilter(), PnlLineSort.Default, 100, null, CancellationToken.None);

        PnlLineRow row = page.Rows.Single(r => r.OrderLineId == orderLineId);

        row.ProductId.Should().BeNull();
        row.ChannelProductId.Should().Be(channelProductId);
        row.CostStatus.Should().BeNull();
    }

    [Fact]
    public async Task GetLinesAsync_ProjectsTheOrderedQuantityFromTheJoinedReference()
    {
        string database = NewDatabaseName();
        Guid orderLineId = Guid.Parse("0000000b-0000-0000-0000-00000000000b");

        using (FinanceDbContext seed = CreateContext(database, TenantId))
        {
            seed.PnlLines.Add(Line(Guid.NewGuid(), orderLineId, "RUB", Day1));

            OrderLineRef reference = Reference(orderLineId, ChannelId);
            reference.Quantity = 4;
            seed.OrderLineRefs.Add(reference);

            await seed.SaveChangesAsync();
        }

        using FinanceDbContext context = CreateContext(database, TenantId);
        PnlReadStore store = new PnlReadStore(context, CreateTenantContext(TenantId));

        PnlLinePage page = await store.GetLinesAsync("RUB", new PnlLineFilter(), PnlLineSort.Default, 100, null, CancellationToken.None);

        page.Rows.Should().ContainSingle();
        page.Rows[0].Quantity.Should().Be(4);
    }

    [Fact]
    public async Task GetLinesAsync_ProjectsProductIdFromOrderLineRefWithoutCostFact()
    {
        string database = NewDatabaseName();
        Guid orderLineId = Guid.Parse("0000000c-0000-0000-0000-00000000000c");
        Guid productId = Guid.NewGuid();

        using (FinanceDbContext seed = CreateContext(database, TenantId))
        {
            seed.PnlLines.Add(Line(Guid.NewGuid(), orderLineId, "RUB", Day1));

            OrderLineRef reference = Reference(orderLineId, ChannelId);
            reference.ProductId = productId;
            seed.OrderLineRefs.Add(reference);

            await seed.SaveChangesAsync();
        }

        using FinanceDbContext context = CreateContext(database, TenantId);
        PnlReadStore store = new PnlReadStore(context, CreateTenantContext(TenantId));

        PnlLinePage page = await store.GetLinesAsync("RUB", new PnlLineFilter(), PnlLineSort.Default, 100, null, CancellationToken.None);

        PnlLineRow row = page.Rows.Should().ContainSingle().Subject;

        row.ProductId.Should().Be(productId);
    }

    [Fact]
    public async Task GetLinesAsync_FiltersByChannelProductIdIndependentlyOfTheProduct()
    {
        string database = NewDatabaseName();
        Guid firstLine = Guid.Parse("00000009-0000-0000-0000-000000000009");
        Guid secondLine = Guid.Parse("0000000a-0000-0000-0000-00000000000a");
        Guid channelProductId = Guid.Parse("cdcdcdcd-cdcd-cdcd-cdcd-cdcdcdcdcdcd");

        using (FinanceDbContext seed = CreateContext(database, TenantId))
        {
            seed.PnlLines.Add(Line(Guid.NewGuid(), firstLine, "RUB", Day1));
            seed.PnlLines.Add(Line(Guid.NewGuid(), secondLine, "RUB", Day1));
            seed.OrderLineRefs.Add(Reference(firstLine, ChannelId, channelProductId));
            seed.OrderLineRefs.Add(Reference(secondLine, ChannelId, Guid.NewGuid()));

            await seed.SaveChangesAsync();
        }

        using FinanceDbContext context = CreateContext(database, TenantId);
        PnlReadStore store = new PnlReadStore(context, CreateTenantContext(TenantId));

        PnlLinePage page = await store.GetLinesAsync(
            "RUB",
            new PnlLineFilter { ChannelProductId = channelProductId },
            PnlLineSort.Default,
            100,
            null,
            CancellationToken.None);

        page.Rows.Should().ContainSingle();
        page.Rows[0].OrderLineId.Should().Be(firstLine);
    }

    [Fact]
    public async Task GetLinesAsync_PrefersResolvedCostProductId_OverChannelProductId()
    {
        string database = NewDatabaseName();
        Guid orderLineId = Guid.Parse("00000006-0000-0000-0000-000000000006");
        Guid channelProductId = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee");
        Guid resolvedProductId = Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff");

        using (FinanceDbContext seed = CreateContext(database, TenantId))
        {
            seed.PnlLines.Add(Line(Guid.NewGuid(), orderLineId, "RUB", Day1));
            seed.OrderLineRefs.Add(Reference(orderLineId, ChannelId, channelProductId));
            seed.OrderLineCosts.Add(Cost(orderLineId, resolvedProductId));

            await seed.SaveChangesAsync();
        }

        using FinanceDbContext context = CreateContext(database, TenantId);
        PnlReadStore store = new PnlReadStore(context, CreateTenantContext(TenantId));

        PnlLinePage page = await store.GetLinesAsync("RUB", new PnlLineFilter(), PnlLineSort.Default, 100, null, CancellationToken.None);

        page.Rows.Single(r => r.OrderLineId == orderLineId).ProductId.Should().Be(resolvedProductId);
    }

    [Fact]
    public async Task GetLinesAsync_WithoutCostOrChannelProductId_LeavesProductIdNull()
    {
        string database = NewDatabaseName();
        Guid orderLineId = Guid.Parse("00000007-0000-0000-0000-000000000007");

        using (FinanceDbContext seed = CreateContext(database, TenantId))
        {
            seed.PnlLines.Add(Line(Guid.NewGuid(), orderLineId, "RUB", Day1));
            seed.OrderLineRefs.Add(Reference(orderLineId, ChannelId));

            await seed.SaveChangesAsync();
        }

        using FinanceDbContext context = CreateContext(database, TenantId);
        PnlReadStore store = new PnlReadStore(context, CreateTenantContext(TenantId));

        PnlLinePage page = await store.GetLinesAsync("RUB", new PnlLineFilter(), PnlLineSort.Default, 100, null, CancellationToken.None);

        page.Rows.Single(r => r.OrderLineId == orderLineId).ProductId.Should().BeNull();
    }

    [Fact]
    public async Task GetLinesAsync_FiltersByDateRangeAndState()
    {
        string database = NewDatabaseName();
        await SeedLinesAsync(database);

        using FinanceDbContext context = CreateContext(database, TenantId);
        PnlReadStore store = new PnlReadStore(context, CreateTenantContext(TenantId));

        PnlLinePage page = await store.GetLinesAsync(
            "RUB",
            new PnlLineFilter { From = Day2, To = Day3, State = PnlLineState.NotCalculated },
            PnlLineSort.Default,
            100,
            null,
            CancellationToken.None);

        page.Rows.Should().HaveCount(1);
        page.Rows[0].SaleDate.Should().Be(Day2);
    }

    [Fact]
    public async Task GetLinesAsync_LineWithoutSale_IsFilteredByItsFinancialPeriod()
    {
        // A non-buyout has no sale date: its only date is the period of the documents behind it.
        string database = NewDatabaseName();
        Guid orderLineId = Guid.Parse("00000010-0000-0000-0000-000000000010");

        using (FinanceDbContext seed = CreateContext(database, TenantId))
        {
            PnlLine nonBuyout = Line(Guid.NewGuid(), orderLineId, "RUB", saleDate: null);
            nonBuyout.FinancialPeriodFrom = Day2;
            nonBuyout.FinancialPeriodTo = Day2;
            nonBuyout.RevenueAmount = null;
            nonBuyout.NetRevenueAmount = -53.84m;
            nonBuyout.DeliveryFeeAmount = -53.84m;

            seed.PnlLines.Add(nonBuyout);
            seed.OrderLineRefs.Add(Reference(orderLineId, ChannelId));

            await seed.SaveChangesAsync();
        }

        using FinanceDbContext context = CreateContext(database, TenantId);
        PnlReadStore store = new PnlReadStore(context, CreateTenantContext(TenantId));

        PnlLinePage inside = await store.GetLinesAsync(
            "RUB", new PnlLineFilter { From = Day2, To = Day2 }, PnlLineSort.Default, 100, null, CancellationToken.None);

        PnlLineRow row = inside.Rows.Should().ContainSingle().Subject;
        row.SaleDate.Should().BeNull();
        row.PeriodDate.Should().Be(Day2);
        row.NetRevenueAmount.Should().Be(-53.84m);

        PnlLinePage outside = await store.GetLinesAsync(
            "RUB", new PnlLineFilter { From = Day3, To = Day3 }, PnlLineSort.Default, 100, null, CancellationToken.None);

        outside.Rows.Should().BeEmpty();
    }

    [Fact]
    public async Task GetLinesAsync_ExcludedByCurrency_AppliesTheOtherFilters()
    {
        string database = NewDatabaseName();
        await SeedLinesAsync(database);

        using FinanceDbContext context = CreateContext(database, TenantId);
        PnlReadStore store = new PnlReadStore(context, CreateTenantContext(TenantId));

        PnlLinePage page = await store.GetLinesAsync(
            "RUB",
            new PnlLineFilter { From = Day3, To = Day3 },
            PnlLineSort.Default,
            100,
            null,
            CancellationToken.None);

        page.Rows.Should().HaveCount(1);
        page.ExcludedByCurrency.Should().Be(1);
    }

    [Fact]
    public async Task GetCurrencyExclusionsAsync_ReportsOnlyTheForeignCurrencyOfTheFilteredRange()
    {
        string database = NewDatabaseName();
        await SeedLinesAsync(database);

        using FinanceDbContext context = CreateContext(database, TenantId);
        PnlReadStore store = new PnlReadStore(context, CreateTenantContext(TenantId));

        IReadOnlyList<PnlCurrencyExclusion> inside = await store.GetCurrencyExclusionsAsync(
            "RUB",
            new PnlLineFilter { From = Day3, To = Day3 },
            CancellationToken.None);

        PnlCurrencyExclusion usd = inside.Should().ContainSingle().Subject;
        usd.Currency.Should().Be("USD");
        usd.Lines.Should().Be(1);
        usd.RevenueAmount.Should().Be(100m);

        IReadOnlyList<PnlCurrencyExclusion> outside = await store.GetCurrencyExclusionsAsync(
            "RUB",
            new PnlLineFilter { From = Day1, To = Day1 },
            CancellationToken.None);

        outside.Should().BeEmpty();
    }

    [Fact]
    public async Task GetLinesAsync_FiltersByCompletenessStates()
    {
        string database = NewDatabaseName();
        Guid completeOrderLine = Guid.Parse("0000000b-0000-0000-0000-00000000000b");
        Guid provisionalOrderLine = Guid.Parse("0000000c-0000-0000-0000-00000000000c");
        Guid overdueOrderLine = Guid.Parse("0000000d-0000-0000-0000-00000000000d");
        Guid exceptionOrderLine = Guid.Parse("0000000e-0000-0000-0000-00000000000e");

        using (FinanceDbContext seed = CreateContext(database, TenantId))
        {
            seed.PnlLines.AddRange(
                Line(Guid.NewGuid(), completeOrderLine, "RUB", Day1),
                Line(Guid.NewGuid(), provisionalOrderLine, "RUB", Day1, completeness: PnlLineCompleteness.Provisional),
                Line(Guid.NewGuid(), overdueOrderLine, "RUB", Day1, completeness: PnlLineCompleteness.Overdue),
                Line(Guid.NewGuid(), exceptionOrderLine, "RUB", Day1, completeness: PnlLineCompleteness.ClosedWithException));

            seed.OrderLineRefs.AddRange(
                Reference(completeOrderLine, ChannelId),
                Reference(provisionalOrderLine, ChannelId),
                Reference(overdueOrderLine, ChannelId),
                Reference(exceptionOrderLine, ChannelId));

            await seed.SaveChangesAsync();
        }

        using FinanceDbContext context = CreateContext(database, TenantId);
        PnlReadStore store = new PnlReadStore(context, CreateTenantContext(TenantId));

        PnlLinePage page = await store.GetLinesAsync(
            "RUB",
            new PnlLineFilter
            {
                CompletenessStates = new[]
                {
                    PnlLineCompleteness.Complete,
                    PnlLineCompleteness.ClosedWithException,
                },
            },
            PnlLineSort.Default,
            100,
            null,
            CancellationToken.None);

        page.Rows.Select(r => r.OrderLineId).Should().BeEquivalentTo(new[] { completeOrderLine, exceptionOrderLine });
    }

    [Fact]
    public async Task GetLinesAsync_WithoutCompletenessStates_ReadsEveryState()
    {
        string database = NewDatabaseName();
        Guid orderLineId = Guid.Parse("0000000f-0000-0000-0000-00000000000f");

        using (FinanceDbContext seed = CreateContext(database, TenantId))
        {
            seed.PnlLines.Add(Line(
                Guid.NewGuid(), orderLineId, "RUB", Day1, completeness: PnlLineCompleteness.ClosedWithException));
            seed.OrderLineRefs.Add(Reference(orderLineId, ChannelId));

            await seed.SaveChangesAsync();
        }

        using FinanceDbContext context = CreateContext(database, TenantId);
        PnlReadStore store = new PnlReadStore(context, CreateTenantContext(TenantId));

        PnlLinePage page = await store.GetLinesAsync("RUB", new PnlLineFilter(), PnlLineSort.Default, 100, null, CancellationToken.None);

        page.Rows.Should().ContainSingle().Which.OrderLineId.Should().Be(orderLineId);
    }

    [Fact]
    public async Task GetLinesAsync_DoesNotReadOtherTenants()
    {
        string database = NewDatabaseName();
        await SeedLinesAsync(database);

        using FinanceDbContext context = CreateContext(database, OtherTenantId);
        PnlReadStore store = new PnlReadStore(context, CreateTenantContext(OtherTenantId));

        PnlLinePage page = await store.GetLinesAsync("RUB", new PnlLineFilter(), PnlLineSort.Default, 100, null, CancellationToken.None);

        page.Rows.Should().BeEmpty();
        page.ExcludedByCurrency.Should().Be(0);
    }

    [Fact]
    public async Task GetLinesAsync_WithoutResolvedTenant_Throws()
    {
        string database = NewDatabaseName();

        using FinanceDbContext context = CreateContext(database, TenantId);
        PnlReadStore store = new PnlReadStore(context, CreateTenantContext(Guid.Empty));

        Func<Task> act = () => store.GetLinesAsync("RUB", new PnlLineFilter(), PnlLineSort.Default, 10, null, CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task StreamForSummaryAsync_AppliesChannelAndProductFiltersBeforeStreaming()
    {
        string database = NewDatabaseName();
        Guid[] orderLines = await SeedLinesAsync(database);

        using FinanceDbContext context = CreateContext(database, TenantId);
        PnlReadStore store = new PnlReadStore(context, CreateTenantContext(TenantId));

        List<PnlLineRow> rows = new();

        await foreach (PnlLineRow row in store.StreamForSummaryAsync(
            "RUB",
            new PnlLineFilter { ChannelId = ChannelId, ProductId = ProductId },
            CancellationToken.None))
        {
            rows.Add(row);
        }

        rows.Should().HaveCount(1);
        rows[0].OrderLineId.Should().Be(orderLines[0]);
    }

    [Fact]
    public async Task GetProductAdjustmentsAsync_UsesNewestLinkedRepresentativePerProduct()
    {
        string database = NewDatabaseName();
        Guid unlinkedOrderLine = Guid.Parse("00000021-0000-0000-0000-000000000021");
        Guid newestLinkedOrderLine = Guid.Parse("00000022-0000-0000-0000-000000000022");
        Guid earlierLinkedOrderLine = Guid.Parse("00000023-0000-0000-0000-000000000023");
        Guid selectedChannelProductId = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");

        using (FinanceDbContext seed = CreateContext(database, TenantId))
        {
            OrderLineRef unlinked = ReferenceWith(
                unlinkedOrderLine,
                ChannelId,
                "line-unlinked",
                "order-unlinked",
                "sku-link",
                DateTimeOffset.UnixEpoch);
            unlinked.ProductId = null;
            unlinked.ChannelProductId = Guid.NewGuid();
            unlinked.UpdatedAt = new DateTimeOffset(2026, 3, 3, 0, 0, 0, TimeSpan.Zero);

            OrderLineRef newestLinked = ReferenceWith(
                newestLinkedOrderLine,
                ChannelId,
                "line-newest",
                "order-newest",
                "sku-link",
                DateTimeOffset.UnixEpoch);
            newestLinked.ProductId = ProductId;
            newestLinked.ChannelProductId = selectedChannelProductId;
            newestLinked.UpdatedAt = new DateTimeOffset(2026, 3, 2, 0, 0, 0, TimeSpan.Zero);

            OrderLineRef earlierLinked = ReferenceWith(
                earlierLinkedOrderLine,
                ChannelId,
                "line-earlier",
                "order-earlier",
                "sku-link",
                DateTimeOffset.UnixEpoch);
            earlierLinked.ProductId = ProductId;
            earlierLinked.ChannelProductId = Guid.NewGuid();
            earlierLinked.UpdatedAt = new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero);

            PnlEntry penalty = Entry(ChannelId, "missing-line", null, "sku-link", Day1);
            penalty.Type = PnlEntryType.Penalty;
            penalty.Amount = 100m;
            penalty.Direction = PnlEntryDirection.Expense;

            seed.OrderLineRefs.AddRange(unlinked, newestLinked, earlierLinked);
            seed.PnlEntries.Add(penalty);
            await seed.SaveChangesAsync();
        }

        using FinanceDbContext context = CreateContext(database, TenantId);
        PnlReadStore store = new PnlReadStore(context, CreateTenantContext(TenantId));

        IReadOnlyList<PnlProductAdjustment> adjustments = await store.GetProductAdjustmentsAsync(
            new PnlLineFilter { ChannelId = ChannelId },
            CancellationToken.None);

        PnlProductAdjustment adjustment = adjustments.Should().ContainSingle().Subject;
        adjustment.ProductId.Should().Be(ProductId);
        adjustment.ChannelProductId.Should().Be(selectedChannelProductId);
    }

    [Fact]
    public async Task GetProductAdjustmentsAsync_UnattributedPenalty_IsFoldedIntoItsProduct()
    {
        string database = NewDatabaseName();
        Guid productOrderLine = Guid.Parse("00000011-0000-0000-0000-000000000011");
        Guid matchedOrderLine = Guid.Parse("00000012-0000-0000-0000-000000000012");

        using (FinanceDbContext seed = CreateContext(database, TenantId))
        {
            OrderLineRef productLine = ReferenceWith(
                productOrderLine,
                ChannelId,
                "line-other",
                "order-other",
                "1804929311",
                DateTimeOffset.UnixEpoch);
            productLine.ProductId = ProductId;

            PnlEntry unmatchedPenalty = Entry(
                ChannelId,
                "WH_RO_SRN_MW.bf7168e6164c47a9abd011ce3e6437a1",
                null,
                "1804929311",
                Day1);
            unmatchedPenalty.Type = PnlEntryType.Penalty;
            unmatchedPenalty.Amount = 7509m;
            unmatchedPenalty.Direction = PnlEntryDirection.Expense;

            PnlEntry matchedPenalty = Entry(ChannelId, "matched-srid", null, "other-product", Day2);
            matchedPenalty.Type = PnlEntryType.Penalty;
            matchedPenalty.Amount = 100m;
            matchedPenalty.Direction = PnlEntryDirection.Expense;

            // An Ozon fine carries no product identity: it stays in the journal as suspense and
            // must not become a product-level adjustment.
            PnlEntry productlessPenalty = Entry(ChannelId, "unmatched-srid", null, string.Empty, Day1);
            productlessPenalty.Type = PnlEntryType.Penalty;
            productlessPenalty.Amount = 500m;
            productlessPenalty.Direction = PnlEntryDirection.Expense;

            seed.PnlEntries.AddRange(unmatchedPenalty, matchedPenalty, productlessPenalty);
            seed.OrderLineRefs.AddRange(
                productLine,
                ReferenceWith(matchedOrderLine, ChannelId, "matched-srid", "order-matched", "other-product", DateTimeOffset.UnixEpoch));

            await seed.SaveChangesAsync();
        }

        using FinanceDbContext context = CreateContext(database, TenantId);
        PnlReadStore store = new PnlReadStore(context, CreateTenantContext(TenantId));

        IReadOnlyList<PnlProductAdjustment> adjustments = await store.GetProductAdjustmentsAsync(
            new PnlLineFilter { ChannelId = ChannelId },
            CancellationToken.None);
        List<PnlLineRow> rows = new();

        await foreach (PnlLineRow row in store.StreamForSummaryAsync(
            "RUB",
            new PnlLineFilter { ChannelId = ChannelId },
            CancellationToken.None))
        {
            rows.Add(row);
        }

        // The fine of an order line that exists is left to that line and the product adjustment is
        // not a P&L line; only the fine matching no line becomes a product-level adjustment.
        rows.Should().BeEmpty();
        adjustments.Should().ContainSingle();
        adjustments[0].ProductId.Should().Be(ProductId);
        adjustments[0].PenaltyAmount.Should().Be(-7509m);
        adjustments[0].PeriodDate.Should().Be(Day1);
        adjustments[0].Currency.Should().Be("RUB");
    }

    [Fact]
    public async Task StreamForSummaryAsync_WithoutResolvedTenant_ThrowsBeforeTheFirstRow()
    {
        // The tenant must fail the call itself, not the caller's loop: a stream that throws halfway
        // would let a report run against the wrong scope for as long as it takes to notice.
        string database = NewDatabaseName();
        await SeedLinesAsync(database);

        using FinanceDbContext context = CreateContext(database, TenantId);
        PnlReadStore store = new PnlReadStore(context, CreateTenantContext(Guid.Empty));

        Func<Task> act = async () =>
        {
            await foreach (PnlLineRow row in store.StreamForSummaryAsync(
                "RUB", new PnlLineFilter(), CancellationToken.None))
            {
                _ = row;
            }
        };

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task GetLinesAsync_NonPositivePageSize_Throws()
    {
        string database = NewDatabaseName();

        using FinanceDbContext context = CreateContext(database, TenantId);
        PnlReadStore store = new PnlReadStore(context, CreateTenantContext(TenantId));

        Func<Task> act = () => store.GetLinesAsync("RUB", new PnlLineFilter(), PnlLineSort.Default, 0, null, CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentOutOfRangeException>();
    }

    [Fact]
    public async Task GetDiagnosticsAsync_AttributesEntriesByLineIdentity()
    {
        string database = NewDatabaseName();
        Guid orderLineId = Guid.Parse("00000001-0000-0000-0000-000000000001");

        using (FinanceDbContext seed = CreateContext(database, TenantId))
        {
            seed.OrderLineRefs.Add(ReferenceWith(orderLineId, ChannelId, "srid-1", "order-1", "sku-1", DateTimeOffset.UnixEpoch));
            seed.PnlEntries.AddRange(
                Entry(ChannelId, "srid-1", null, "sku-1", Day1),
                Entry(ChannelId, "srid-404", null, "sku-1", Day1));

            await seed.SaveChangesAsync();
        }

        using FinanceDbContext context = CreateContext(database, TenantId);
        PnlReadStore store = new PnlReadStore(context, CreateTenantContext(TenantId));

        PnlDiagnosticsResult diagnostics = await store.GetDiagnosticsAsync("RUB", null, Day1, Day1, CancellationToken.None);

        diagnostics.UnattributedEntries.Should().Be(1);
        diagnostics.AmbiguousAttributions.Should().Be(0);
    }

    [Fact]
    public async Task GetDiagnosticsAsync_DoesNotNarrowCandidatesByOrderDate()
    {
        string database = NewDatabaseName();
        Guid orderLineId = Guid.Parse("00000001-0000-0000-0000-000000000001");

        using (FinanceDbContext seed = CreateContext(database, TenantId))
        {
            // The order line was placed long before the period: attribution keys off identities, so
            // narrowing the candidates by OrderDate would silently lose the match.
            seed.OrderLineRefs.Add(ReferenceWith(
                orderLineId, ChannelId, "srid-1", "order-1", "sku-1", new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero)));
            seed.PnlEntries.Add(Entry(ChannelId, "srid-1", null, "sku-1", Day1));

            await seed.SaveChangesAsync();
        }

        using FinanceDbContext context = CreateContext(database, TenantId);
        PnlReadStore store = new PnlReadStore(context, CreateTenantContext(TenantId));

        PnlDiagnosticsResult diagnostics = await store.GetDiagnosticsAsync("RUB", null, Day1, Day1, CancellationToken.None);

        diagnostics.UnattributedEntries.Should().Be(0);
    }

    [Fact]
    public async Task GetDiagnosticsAsync_MatchesAccrualWithoutLineIdentityByOrderKey()
    {
        string database = NewDatabaseName();
        Guid orderLineId = Guid.Parse("00000001-0000-0000-0000-000000000001");

        using (FinanceDbContext seed = CreateContext(database, TenantId))
        {
            seed.OrderLineRefs.Add(ReferenceWith(orderLineId, ChannelId, "srid-1", "order-1", "sku-1", DateTimeOffset.UnixEpoch));
            seed.PnlEntries.Add(Entry(ChannelId, null, "order-1", "sku-1", Day1));

            await seed.SaveChangesAsync();
        }

        using FinanceDbContext context = CreateContext(database, TenantId);
        PnlReadStore store = new PnlReadStore(context, CreateTenantContext(TenantId));

        PnlDiagnosticsResult diagnostics = await store.GetDiagnosticsAsync("RUB", null, Day1, Day1, CancellationToken.None);

        diagnostics.UnattributedEntries.Should().Be(0);
    }

    [Fact]
    public async Task GetDiagnosticsAsync_WithoutEntries_ReportsNoWork()
    {
        string database = NewDatabaseName();

        using (FinanceDbContext seed = CreateContext(database, TenantId))
        {
            seed.OrderLineRefs.Add(Reference(Guid.NewGuid(), ChannelId));
            await seed.SaveChangesAsync();
        }

        using FinanceDbContext context = CreateContext(database, TenantId);
        PnlReadStore store = new PnlReadStore(context, CreateTenantContext(TenantId));

        PnlDiagnosticsResult diagnostics = await store.GetDiagnosticsAsync("RUB", null, Day1, Day3, CancellationToken.None);

        diagnostics.UnattributedEntries.Should().Be(0);
        diagnostics.ControlDifference.Should().Be(0m);
    }

    [Fact]
    public async Task GetDiagnosticsAsync_SumsOpenControlDifferences()
    {
        string database = NewDatabaseName();

        using (FinanceDbContext seed = CreateContext(database, TenantId))
        {
            PnlLine balanced = Line(Guid.Parse("00000000-0000-0000-0000-000000000001"), Guid.NewGuid(), "RUB", Day1);
            balanced.ControlDifferenceAmount = 0m;

            PnlLine open = Line(Guid.Parse("00000000-0000-0000-0000-000000000002"), Guid.NewGuid(), "RUB", Day2);
            open.ControlDifferenceAmount = 3.5m;

            seed.PnlLines.AddRange(balanced, open);
            await seed.SaveChangesAsync();
        }

        using FinanceDbContext context = CreateContext(database, TenantId);
        PnlReadStore store = new PnlReadStore(context, CreateTenantContext(TenantId));

        PnlDiagnosticsResult diagnostics = await store.GetDiagnosticsAsync("RUB", null, Day1, Day3, CancellationToken.None);

        diagnostics.ControlDifference.Should().Be(3.5m);
        diagnostics.LinesWithOpenControlDifference.Should().Be(1);
    }

    [Fact]
    public async Task GetDiagnosticsAsync_CountsAndSumsLinesWithoutProductLink()
    {
        string database = NewDatabaseName();
        Guid linkedOrderLine = Guid.Parse("00000008-0000-0000-0000-000000000008");
        Guid unlinkedOrderLine = Guid.Parse("00000009-0000-0000-0000-000000000009");

        using (FinanceDbContext seed = CreateContext(database, TenantId))
        {
            PnlLine linked = Line(Guid.NewGuid(), linkedOrderLine, "RUB", Day1);
            PnlLine unlinked = Line(Guid.NewGuid(), unlinkedOrderLine, "RUB", Day1);
            unlinked.RevenueAmount = 150m;

            seed.PnlLines.AddRange(linked, unlinked);
            seed.OrderLineRefs.AddRange(
                Reference(linkedOrderLine, ChannelId),
                Reference(unlinkedOrderLine, ChannelId));
            seed.OrderLineCosts.Add(Cost(linkedOrderLine, ProductId));

            await seed.SaveChangesAsync();
        }

        using FinanceDbContext context = CreateContext(database, TenantId);
        PnlReadStore store = new PnlReadStore(context, CreateTenantContext(TenantId));

        PnlDiagnosticsResult diagnostics = await store.GetDiagnosticsAsync("RUB", null, Day1, Day1, CancellationToken.None);

        diagnostics.LinesWithoutProductLink.Should().Be(1);
        diagnostics.UnlinkedRevenueAmount.Should().Be(150m);
    }

    [Fact]
    public async Task GetDiagnosticsAsync_WithoutUnlinkedLines_ReportsZero()
    {
        string database = NewDatabaseName();
        Guid orderLineId = Guid.Parse("0000000a-0000-0000-0000-00000000000a");

        using (FinanceDbContext seed = CreateContext(database, TenantId))
        {
            seed.PnlLines.Add(Line(Guid.NewGuid(), orderLineId, "RUB", Day1));
            seed.OrderLineRefs.Add(Reference(orderLineId, ChannelId));
            seed.OrderLineCosts.Add(Cost(orderLineId, ProductId));

            await seed.SaveChangesAsync();
        }

        using FinanceDbContext context = CreateContext(database, TenantId);
        PnlReadStore store = new PnlReadStore(context, CreateTenantContext(TenantId));

        PnlDiagnosticsResult diagnostics = await store.GetDiagnosticsAsync("RUB", null, Day1, Day1, CancellationToken.None);

        diagnostics.LinesWithoutProductLink.Should().Be(0);
        diagnostics.UnlinkedRevenueAmount.Should().Be(0m);
    }

    [Fact]
    public async Task GetDiagnosticsAsync_ReportsTheReportingCurrencyAndDisclosesTheRest()
    {
        string database = NewDatabaseName();
        Guid rubOrderLine = Guid.Parse("0000000f-0000-0000-0000-000000000046");
        Guid usdOrderLine = Guid.Parse("0000000f-0000-0000-0000-000000000047");

        using (FinanceDbContext seed = CreateContext(database, TenantId))
        {
            PnlLine rub = Line(Guid.NewGuid(), rubOrderLine, "RUB", Day1);
            rub.ControlDifferenceAmount = 1m;

            PnlLine usd = Line(Guid.NewGuid(), usdOrderLine, "USD", Day1);
            usd.ControlDifferenceAmount = 10m;

            PnlEntry rubEntry = Entry(ChannelId, "srid-rub", null, "sku-1", Day1);
            PnlEntry usdEntry = Entry(ChannelId, "srid-usd", null, "sku-1", Day1);
            usdEntry.Currency = "USD";

            seed.PnlLines.AddRange(rub, usd);
            seed.OrderLineRefs.AddRange(Reference(rubOrderLine, ChannelId), Reference(usdOrderLine, ChannelId));
            seed.PnlEntries.AddRange(rubEntry, usdEntry);

            await seed.SaveChangesAsync();
        }

        using FinanceDbContext context = CreateContext(database, TenantId);
        PnlReadStore store = new PnlReadStore(context, CreateTenantContext(TenantId));

        PnlDiagnosticsResult diagnostics =
            await store.GetDiagnosticsAsync("RUB", null, Day1, Day1, CancellationToken.None);

        // The diagnostics sit next to a single-currency summary: a figure that summed both currencies
        // would describe a population the summary never shows.
        diagnostics.Currency.Should().Be("RUB");
        diagnostics.ControlDifference.Should().Be(1m);
        diagnostics.UnattributedEntries.Should().Be(1);
        diagnostics.LinesWithoutProductLink.Should().Be(1);
        diagnostics.UnlinkedRevenueAmount.Should().Be(100m);

        // The money left out is still disclosed, in its own currency.
        diagnostics.ExcludedByCurrency.Should().Be(1);
        PnlCurrencyExclusion usdExclusion = diagnostics.ExcludedCurrencies.Should().ContainSingle().Subject;
        usdExclusion.Currency.Should().Be("USD");
        usdExclusion.RevenueAmount.Should().Be(100m);
    }

    [Fact]
    public async Task GetDiagnosticsAsync_NarrowsEveryFigureToTheRequestedChannel()
    {
        string database = NewDatabaseName();
        Guid ownOrderLine = Guid.Parse("0000000f-0000-0000-0000-000000000048");
        Guid foreignOrderLine = Guid.Parse("0000000f-0000-0000-0000-000000000049");

        using (FinanceDbContext seed = CreateContext(database, TenantId))
        {
            PnlLine own = Line(Guid.NewGuid(), ownOrderLine, "RUB", Day1);
            own.ControlDifferenceAmount = 1m;

            PnlLine foreign = Line(Guid.NewGuid(), foreignOrderLine, "RUB", Day1);
            foreign.ControlDifferenceAmount = 10m;

            seed.PnlLines.AddRange(own, foreign);
            seed.OrderLineRefs.AddRange(
                Reference(ownOrderLine, ChannelId),
                Reference(foreignOrderLine, OtherChannelId));
            seed.PnlEntries.AddRange(
                Entry(ChannelId, "srid-own", null, "sku-1", Day1),
                Entry(OtherChannelId, "srid-foreign", null, "sku-1", Day1));

            await seed.SaveChangesAsync();
        }

        using FinanceDbContext context = CreateContext(database, TenantId);
        PnlReadStore store = new PnlReadStore(context, CreateTenantContext(TenantId));

        PnlDiagnosticsResult diagnostics =
            await store.GetDiagnosticsAsync("RUB", ChannelId, Day1, Day1, CancellationToken.None);

        // Both lines carry no product link and both entries are unattributed, so an unscoped read
        // would double every figure below — the diagnostics of a channel must not report the
        // cabinet totals.
        diagnostics.ControlDifference.Should().Be(1m);
        diagnostics.UnattributedEntries.Should().Be(1);
        diagnostics.LinesWithoutProductLink.Should().Be(1);
        diagnostics.UnlinkedRevenueAmount.Should().Be(100m);
    }

    [Fact]
    public void ParseCursor_RejectsMalformedToken()
    {
        Action act = () => PnlLineCursor.Parse("not-a-guid", PnlLineSort.Default);

        act.Should().Throw<ValidationException>();
    }

    [Fact]
    public void ParseCursor_RejectsATokenOfAnotherSort()
    {
        // The token names the ordering it was built for: continuing another one would skip or
        // repeat rows.
        PnlLineSort dateSort = PnlLineSort.Default;

        Action act = () => PnlLineCursor.Parse(
            $"margin|desc|10.00|{Guid.Parse("33333333-3333-3333-3333-333333333333")}",
            dateSort);

        act.Should().Throw<ValidationException>();
    }

    [Fact]
    public void ParseCursor_TreatsBlankTokenAsFirstPage()
    {
        PnlLineCursor.Parse(null, PnlLineSort.Default).Should().BeNull();
        PnlLineCursor.Parse("  ", PnlLineSort.Default).Should().BeNull();
    }

    [Fact]
    public void Cursor_RoundTripsTheMarginAndTheIdentifier()
    {
        PnlLineSort sort = new PnlLineSort { Key = PnlLineSortKey.Margin, Descending = true };
        Guid id = Guid.Parse("44444444-4444-4444-4444-444444444444");

        PnlLineCursor cursor = PnlLineCursor.Parse($"margin|desc|1234.50|{id}", sort)!;

        cursor.Key.Should().Be(PnlLineSortKey.Margin);
        cursor.Descending.Should().BeTrue();
        cursor.MarginValue.Should().Be(1234.50m);
        cursor.Id.Should().Be(id);
    }

    [Fact]
    public async Task GetLinesAsync_FiltersByMultipleProductIds()
    {
        // Arrange: three lines of three products; the filter keeps the first and the third.
        string database = NewDatabaseName();
        Guid firstLine = Guid.Parse("00000011-0000-0000-0000-000000000011");
        Guid secondLine = Guid.Parse("00000012-0000-0000-0000-000000000012");
        Guid thirdLine = Guid.Parse("00000013-0000-0000-0000-000000000013");
        Guid firstProduct = Guid.Parse("00000021-0000-0000-0000-000000000021");
        Guid secondProduct = Guid.Parse("00000022-0000-0000-0000-000000000022");
        Guid thirdProduct = Guid.Parse("00000023-0000-0000-0000-000000000023");

        using (FinanceDbContext seed = CreateContext(database, TenantId))
        {
            seed.PnlLines.AddRange(
                Line(Guid.NewGuid(), firstLine, "RUB", Day1),
                Line(Guid.NewGuid(), secondLine, "RUB", Day1),
                Line(Guid.NewGuid(), thirdLine, "RUB", Day1));
            seed.OrderLineRefs.AddRange(
                Reference(firstLine, ChannelId),
                Reference(secondLine, ChannelId),
                Reference(thirdLine, ChannelId));
            seed.OrderLineCosts.AddRange(
                Cost(firstLine, firstProduct),
                Cost(secondLine, secondProduct),
                Cost(thirdLine, thirdProduct));

            await seed.SaveChangesAsync();
        }

        using FinanceDbContext context = CreateContext(database, TenantId);
        PnlReadStore store = new PnlReadStore(context, CreateTenantContext(TenantId));

        // Act
        PnlLinePage page = await store.GetLinesAsync(
            "RUB",
            new PnlLineFilter { ProductIds = new[] { firstProduct, thirdProduct } },
            PnlLineSort.Default,
            100,
            null,
            CancellationToken.None);

        // Assert
        page.Rows.Select(row => row.ProductId).Should().BeEquivalentTo(new[] { firstProduct, thirdProduct });
    }

    private static async Task<Guid[]> SeedLinesAsync(string database)
    {
        Guid firstOrderLine = Guid.Parse("00000001-0000-0000-0000-000000000001");
        Guid secondOrderLine = Guid.Parse("00000002-0000-0000-0000-000000000002");
        Guid thirdOrderLine = Guid.Parse("00000003-0000-0000-0000-000000000003");
        Guid otherCurrencyOrderLine = Guid.Parse("00000004-0000-0000-0000-000000000004");

        using FinanceDbContext context = CreateContext(database, TenantId);

        context.PnlLines.AddRange(
            Line(Guid.Parse("00000000-0000-0000-0000-000000000001"), firstOrderLine, "RUB", Day1),
            Line(Guid.Parse("00000000-0000-0000-0000-000000000002"), secondOrderLine, "RUB", Day2, PnlLineState.NotCalculated),
            Line(Guid.Parse("00000000-0000-0000-0000-000000000003"), thirdOrderLine, "RUB", Day3),
            Line(Guid.Parse("00000000-0000-0000-0000-000000000004"), otherCurrencyOrderLine, "USD", Day3));

        context.OrderLineRefs.AddRange(
            Reference(firstOrderLine, ChannelId),
            Reference(secondOrderLine, ChannelId),
            Reference(thirdOrderLine, OtherChannelId),
            Reference(otherCurrencyOrderLine, ChannelId));

        context.OrderLineCosts.Add(Cost(firstOrderLine, ProductId));

        await context.SaveChangesAsync();

        return new[] { firstOrderLine, secondOrderLine, thirdOrderLine };
    }

    private static PnlLine Line(
        Guid id,
        Guid orderLineId,
        string currency,
        DateOnly? saleDate,
        PnlLineState state = PnlLineState.Calculated,
        PnlLineCompleteness completeness = PnlLineCompleteness.Complete,
        decimal netRevenue = 90m,
        decimal? productionCost = null,
        bool? productionCostIsComplete = null)
    {
        return new PnlLine
        {
            Id = id,
            OrderLineId = orderLineId,
            Currency = currency,
            SaleDate = saleDate,
            State = state,
            RevenueAmount = 100m,
            NetRevenueAmount = netRevenue,
            ProductionCostAmount = productionCost,
            ProductionCostIsComplete = productionCostIsComplete,
            EntryCount = 1,
            CompletenessState = completeness,
            CreatedAt = DateTimeOffset.UnixEpoch,
        };
    }

    private static OrderLineRef Reference(Guid orderLineId, Guid channelId, Guid? channelProductId = null)
    {
        return new OrderLineRef
        {
            OrderLineId = orderLineId,
            OrderId = Guid.NewGuid(),
            ChannelId = channelId,
            ExternalOrderId = "order-" + orderLineId,
            ExternalLineId = "line-" + orderLineId,
            ExternalProductId = "product",
            ChannelProductId = channelProductId,
            Quantity = 1,
            OrderDate = DateTimeOffset.UnixEpoch,
            Currency = "RUB",
            UpdatedAt = DateTimeOffset.UnixEpoch,
        };
    }

    private static OrderLineRef ReferenceWith(
        Guid orderLineId,
        Guid channelId,
        string externalLineId,
        string externalOrderId,
        string externalProductId,
        DateTimeOffset orderDate)
    {
        return new OrderLineRef
        {
            OrderLineId = orderLineId,
            OrderId = Guid.NewGuid(),
            ChannelId = channelId,
            ExternalOrderId = externalOrderId,
            ExternalLineId = externalLineId,
            ExternalProductId = externalProductId,
            Quantity = 1,
            OrderDate = orderDate,
            Currency = "RUB",
            UpdatedAt = DateTimeOffset.UnixEpoch,
        };
    }

    private static PnlEntry Entry(
        Guid channelId,
        string? externalLineId,
        string? externalOrderId,
        string externalProductId,
        DateOnly documentDate)
    {
        return new PnlEntry
        {
            Id = Guid.NewGuid(),
            Source = externalLineId == null ? PnlSource.OzonAccrual : PnlSource.WbReport,
            ReportInstanceKey = "report",
            ExternalEntryId = Guid.NewGuid().ToString(),
            ChannelId = channelId,
            ExternalOrderId = externalOrderId,
            ExternalLineId = externalLineId,
            ExternalProductId = externalProductId,
            Kind = PnlEntryKind.Component,
            Type = PnlEntryType.Sale,
            Amount = 100m,
            Direction = PnlEntryDirection.Income,
            Currency = "RUB",
            DocumentDate = documentDate,
            PeriodFrom = documentDate,
            PeriodTo = documentDate,
            ImportedAt = DateTimeOffset.UnixEpoch,
            CreatedAt = DateTimeOffset.UnixEpoch,
        };
    }

    private static OrderLineCost Cost(Guid orderLineId, Guid productId)
    {
        return new OrderLineCost
        {
            OrderLineId = orderLineId,
            Status = OrderLineCostStatus.Resolved,
            ProductId = productId,
            AsOfDate = Day1,
            Quantity = 1,
            ResolvedAt = DateTimeOffset.UnixEpoch,
            CreatedAt = DateTimeOffset.UnixEpoch,
        };
    }

    private static OrderLineCost UnresolvedCost(Guid orderLineId)
    {
        return new OrderLineCost
        {
            OrderLineId = orderLineId,
            Status = OrderLineCostStatus.ProductNotLinked,
            ProductId = null,
            AsOfDate = Day1,
            Quantity = 1,
            IsComplete = false,
            ResolvedAt = DateTimeOffset.UnixEpoch,
            CreatedAt = DateTimeOffset.UnixEpoch,
        };
    }

    private static FinanceDbContext CreateContext(string database, Guid tenantId)
    {
        DbContextOptions<FinanceDbContext> options = new DbContextOptionsBuilder<FinanceDbContext>()
            .UseInMemoryDatabase(database)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        return new FinanceDbContext(options, CreateTenantContext(tenantId));
    }

    private static ITenantContext CreateTenantContext(Guid tenantId)
    {
        Mock<ITenantContext> tenant = new Mock<ITenantContext>();
        tenant.SetupGet(t => t.TenantId).Returns(tenantId == Guid.Empty ? null : tenantId);

        return tenant.Object;
    }

    private static string NewDatabaseName()
    {
        return "pnl-read-" + Guid.NewGuid();
    }
}
