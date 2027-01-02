using Delobytes.App.Backend.Finance.Application.Queries;
using Delobytes.App.Backend.Finance.Application.ReadModels;
using Delobytes.App.Backend.Tests.Application.Finance.Fakes;
using FluentAssertions;

namespace Delobytes.App.Backend.Tests.Application.Finance;

/// <summary>
/// Tests for the overview page snapshot: one repeatable-read scope, one period scan for the
/// overview axes and one for the series; the rankings reuse the product groups of the overview fold
/// and adjustments/exclusions are read once per period instead of once per block.
/// </summary>
public class GetPnlOverviewSnapshotQueryHandlerTests
{
    private static readonly Guid ChannelOne = Guid.NewGuid();
    private static readonly Guid ProductA = Guid.NewGuid();
    private static readonly Guid ProductB = Guid.NewGuid();

    [Fact]
    public async Task GetSnapshot_ReadsThePeriodOnceForEveryBlockInOneScope()
    {
        PnlReadStoreFake store = new(BuildRows()) { AppliesPeriodFilter = true };
        PnlReadSnapshotFake snapshot = new();
        GetPnlOverviewSnapshotQueryHandler handler = BuildHandler(store, snapshot);

        PnlOverviewSnapshotResponse response = await handler.Handle(
            new GetPnlOverviewSnapshotQuery
            {
                Filter = BuildFilter(),
                Granularity = PnlPeriodGranularity.Month,
            },
            CancellationToken.None);

        snapshot.Begins.Should().Be(1);
        store.SummaryReads.Should().Be(2);
        store.AdjustmentReads.Should().Be(1);
        store.ExclusionReads.Should().Be(1);

        response.Overview.Totals!.RevenueAmount.Should().Be(2000m);
        response.Overview.ProductCount.Should().Be(2);
        response.Series.Rows.Should().ContainSingle();
        response.Series.GroupBy.Should().Be(PnlSummaryGroupBy.None);
        response.RankingTop.Descending.Should().BeTrue();
        response.RankingTop.Rows.Select(row => row.ProductId).Should().Equal(ProductA, ProductB);
        response.RankingBottom.Descending.Should().BeFalse();
        response.RankingBottom.Rows.Select(row => row.ProductId).Should().Equal(ProductB, ProductA);
    }

    [Fact]
    public async Task GetSnapshot_WithComparison_ReadsComparisonOnceAndKeepsExclusionsPerPeriod()
    {
        PnlReadStoreFake store = new(BuildRows()) { AppliesPeriodFilter = true };
        PnlReadSnapshotFake snapshot = new();
        GetPnlOverviewSnapshotQueryHandler handler = BuildHandler(store, snapshot);

        await handler.Handle(
            new GetPnlOverviewSnapshotQuery
            {
                Filter = BuildFilter(),
                ComparisonFrom = new DateOnly(2026, 7, 1),
                ComparisonTo = new DateOnly(2026, 7, 31),
                Granularity = PnlPeriodGranularity.Month,
            },
            CancellationToken.None);

        snapshot.Begins.Should().Be(1);
        store.SummaryReads.Should().Be(3);
        store.AdjustmentReads.Should().Be(2);
        store.ExclusionReads.Should().Be(1);
    }

    private static GetPnlOverviewSnapshotQueryHandler BuildHandler(
        PnlReadStoreFake store,
        PnlReadSnapshotFake snapshot)
    {
        return new GetPnlOverviewSnapshotQueryHandler(
            store,
            new InMemoryPnlExpenseStore(),
            snapshot,
            PnlTestData.SettingsProvider().Object,
            PnlTestData.Lookup().Object,
            new Delobytes.Testing.FixedTimeProvider(new DateTimeOffset(2026, 9, 15, 12, 0, 0, TimeSpan.Zero)));
    }

    private static PnlQueryFilter BuildFilter()
    {
        return new PnlQueryFilter
        {
            From = new DateOnly(2026, 8, 1),
            To = new DateOnly(2026, 8, 31),
        };
    }

    private static List<PnlLineRow> BuildRows()
    {
        return new List<PnlLineRow>
        {
            PnlTestData.Row(
                new DateOnly(2026, 8, 1),
                revenue: 1000m,
                netRevenue: 800m,
                cost: 500m,
                productId: ProductA,
                channelId: ChannelOne),
            PnlTestData.Row(
                new DateOnly(2026, 8, 2),
                revenue: 1000m,
                netRevenue: 900m,
                cost: 700m,
                productId: ProductB,
                channelId: ChannelOne),
        };
    }
}
