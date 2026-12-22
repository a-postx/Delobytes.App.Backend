using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Contracts.Accounting;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Finance.Application.Interfaces;
using Delobytes.App.Backend.Finance.Application.Queries;
using Delobytes.App.Backend.Finance.Application.ReadModels;
using Delobytes.App.Backend.Tests.Application.Finance.Fakes;
using FluentAssertions;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Tests.Application.Finance;

/// <summary>
/// Tests for the margin dashboard handler: the period fold serves the totals and channels, the
/// comparison is a fold of its own, and the dynamics series is folded at the requested horizon.
/// </summary>
public class GetMarginDashboardQueryHandlerTests
{
    private static readonly Guid ChannelA = Guid.NewGuid();
    private static readonly Guid ChannelB = Guid.NewGuid();

    [Fact]
    public async Task GetDashboard_ReportsMarginStructureAndChannelsFromThePeriodFold()
    {
        List<PnlLineRow> rows = new()
        {
            Row(new DateOnly(2026, 8, 5), revenue: 1000m, netRevenue: 900m, cost: 500m, ChannelA),
            Row(new DateOnly(2026, 8, 6), revenue: 500m, netRevenue: 450m, cost: 250m, ChannelB),
            Row(new DateOnly(2026, 8, 7), revenue: 300m, netRevenue: 270m, cost: null, ChannelB),
        };

        PnlReadStoreFake store = new(rows) { AppliesPeriodFilter = true };

        PnlMarginDashboardResponse response = await BuildHandler(store).Handle(
            new GetMarginDashboardQuery { Filter = BuildFilter(), AsOf = new DateOnly(2026, 8, 17) },
            CancellationToken.None);

        response.Currency.Should().Be("RUB");
        response.Margin.Amount.Should().Be(600m);
        response.Margin.ContributionMarginPercent.Should().BeApproximately(600m / 1350m * 100m, 0.0001m);
        response.Margin.CoveragePercent.Should().Be(83.3m);
        response.Margin.IsComplete.Should().BeFalse();
        response.Margin.IsPartial.Should().BeTrue();

        response.Margin.Structure.RevenueAmount.Should().Be(1800m);
        response.Margin.Structure.DeductionsAmount.Should().Be(180m);
        response.Margin.Structure.WithoutCostAmount.Should().Be(270m);
        response.Margin.Structure.CostAmount.Should().Be(750m);
        response.Margin.Structure.MarginAmount.Should().Be(600m);
        response.Margin.Structure.DeductionsPercent.Should().Be(10m);
        response.Margin.Structure.WithoutCostPercent.Should().Be(15m);
        response.Margin.Structure.CostPercent.Should().Be(41.7m);
        response.Margin.Structure.MarginPercent.Should().Be(33.3m);

        // The tax estimate covers every taxed line, while the tax-adjusted margin only exists for
        // the lines whose margin is known: the line without cost stays outside both the margin and
        // its tax layer.
        response.Margin.Tax.HasTaxProfile.Should().BeTrue();
        response.Margin.Tax.EstimatedTaxAmount.Should().Be(108m);
        response.Margin.Tax.TaxAdjustedMarginAmount.Should().Be(510m);
        response.Margin.Tax.IsComplete.Should().BeFalse();

        response.Channels.Should().HaveCount(2);
        response.Channels[0].ChannelId.Should().Be(ChannelA);
        response.Channels[0].Margin.Should().Be(400m);
        response.Channels[0].CoveragePercent.Should().Be(100m);
        response.Channels[0].SharePercent.Should().Be(66.7m);
        response.Channels[1].ChannelId.Should().Be(ChannelB);
        response.Channels[1].CoveragePercent.Should().Be(62.5m);
        response.Channels[1].SharePercent.Should().Be(33.3m);

        // One fold of the period plus one fold of the series; no other read is needed.
        store.StreamCount.Should().Be(2);
    }

    [Fact]
    public async Task GetDashboard_ComparisonRange_IsASecondFoldOfItsOwn()
    {
        List<PnlLineRow> rows = new()
        {
            Row(new DateOnly(2026, 7, 10), revenue: 1000m, netRevenue: 900m, cost: 600m, ChannelA),
            Row(new DateOnly(2026, 8, 10), revenue: 1500m, netRevenue: 1300m, cost: 700m, ChannelA),
        };

        PnlReadStoreFake store = new(rows) { AppliesPeriodFilter = true };

        PnlMarginDashboardResponse response = await BuildHandler(store).Handle(
            new GetMarginDashboardQuery
            {
                Filter = BuildFilter(),
                ComparisonFrom = new DateOnly(2026, 7, 1),
                ComparisonTo = new DateOnly(2026, 7, 31),
            },
            CancellationToken.None);

        response.Margin.Amount.Should().Be(600m);
        response.Margin.PreviousAmount.Should().Be(300m);
        response.Margin.DeltaPercent.Should().Be(100m);
        response.Margin.DeltaAmount.Should().Be(300m);

        // Period fold, comparison fold and the series fold.
        store.StreamCount.Should().Be(3);
    }

    [Fact]
    public async Task GetDashboard_MarginDelta_StaysHiddenWhileTheCoverageIsTooLow()
    {
        List<PnlLineRow> rows = new()
        {
            Row(new DateOnly(2026, 7, 10), revenue: 1000m, netRevenue: 900m, cost: 600m, ChannelA),
            Row(new DateOnly(2026, 8, 10), revenue: 1000m, netRevenue: 900m, cost: 500m, ChannelA),
            Row(new DateOnly(2026, 8, 11), revenue: 9000m, netRevenue: 8000m, cost: null, ChannelA),
        };

        PnlReadStoreFake store = new(rows) { AppliesPeriodFilter = true };

        PnlMarginDashboardResponse response = await BuildHandler(store).Handle(
            new GetMarginDashboardQuery
            {
                Filter = BuildFilter(),
                ComparisonFrom = new DateOnly(2026, 7, 1),
                ComparisonTo = new DateOnly(2026, 7, 31),
            },
            CancellationToken.None);

        response.Margin.CoveragePercent.Should().Be(10m);
        response.Margin.DeltaPercent.Should().BeNull();
        response.Margin.DeltaAmount.Should().BeNull();
        response.Margin.IsComplete.Should().BeFalse();
    }

    [Fact]
    public async Task GetDashboard_Series_IsSplitByChannelAndMarksTheBucketInProgress()
    {
        List<PnlLineRow> rows = new()
        {
            Row(new DateOnly(2026, 8, 5), revenue: 1000m, netRevenue: 900m, cost: 500m, ChannelA),
            Row(new DateOnly(2026, 8, 6), revenue: 500m, netRevenue: 450m, cost: 250m, ChannelB),
        };

        PnlReadStoreFake store = new(rows) { AppliesPeriodFilter = true };

        PnlMarginDashboardResponse response = await BuildHandler(store).Handle(
            new GetMarginDashboardQuery
            {
                Filter = BuildFilter(),
                Horizon = MarginHorizon.Month,
                AsOf = new DateOnly(2026, 8, 17),
            },
            CancellationToken.None);

        response.Series.Horizon.Should().Be(MarginHorizon.Month);
        response.Series.From.Should().Be(new DateOnly(2026, 8, 1));
        response.Series.To.Should().Be(new DateOnly(2026, 8, 31));
        response.Series.Points.Should().ContainSingle();

        PnlMarginDashboardPointView last = response.Series.Points[0];
        last.PeriodStart.Should().Be(new DateOnly(2026, 8, 1));
        last.PeriodEnd.Should().Be(new DateOnly(2026, 8, 31));
        last.IsPartial.Should().BeTrue();
        last.Margin.Should().Be(600m);
        last.CoveragePercent.Should().Be(100m);

        PnlMarginDashboardChannelPointView channelA = last.Channels
            .Should().ContainSingle(item => item.ChannelId == ChannelA).Subject;
        channelA.Margin.Should().Be(400m);
        PnlMarginDashboardChannelPointView channelB = last.Channels
            .Should().ContainSingle(item => item.ChannelId == ChannelB).Subject;
        channelB.Margin.Should().Be(200m);
    }

    [Theory]
    [InlineData(MarginHorizon.Month, 1, "2026-08-01")]
    [InlineData(MarginHorizon.Week, 6, "2026-08-31")]
    [InlineData(MarginHorizon.Day, 31, "2026-08-31")]
    public async Task GetDashboard_Series_CoversTheSelectedPeriodAtTheHorizon(
        MarginHorizon horizon,
        int expectedPoints,
        string expectedLastStart)
    {
        PnlReadStoreFake store = new(new List<PnlLineRow>()) { AppliesPeriodFilter = true };

        PnlMarginDashboardResponse response = await BuildHandler(store).Handle(
            new GetMarginDashboardQuery
            {
                Filter = BuildFilter(),
                Horizon = horizon,
                AsOf = new DateOnly(2026, 8, 31),
            },
            CancellationToken.None);

        response.Series.From.Should().Be(new DateOnly(2026, 8, 1));
        response.Series.To.Should().Be(new DateOnly(2026, 8, 31));
        response.Series.Points.Should().HaveCount(expectedPoints);
        response.Series.Points[^1].PeriodStart.Should().Be(DateOnly.Parse(expectedLastStart));
        response.Series.Points[^1].IsPartial.Should().BeTrue();
    }

    [Fact]
    public async Task GetDashboard_Series_FollowsThePeriodRange()
    {
        PnlReadStoreFake store = new(new List<PnlLineRow>()) { AppliesPeriodFilter = true };

        PnlMarginDashboardResponse day = await BuildHandler(store).Handle(
            new GetMarginDashboardQuery
            {
                Filter = new PnlQueryFilter
                {
                    From = new DateOnly(2026, 8, 10),
                    To = new DateOnly(2026, 8, 12),
                },
                Horizon = MarginHorizon.Day,
                AsOf = new DateOnly(2026, 8, 31),
            },
            CancellationToken.None);

        day.Series.From.Should().Be(new DateOnly(2026, 8, 10));
        day.Series.To.Should().Be(new DateOnly(2026, 8, 12));
        day.Series.Points.Should().HaveCount(3);

        PnlMarginDashboardResponse month = await BuildHandler(store).Handle(
            new GetMarginDashboardQuery
            {
                Filter = new PnlQueryFilter
                {
                    From = new DateOnly(2026, 6, 1),
                    To = new DateOnly(2026, 8, 31),
                },
                Horizon = MarginHorizon.Month,
                AsOf = new DateOnly(2026, 8, 31),
            },
            CancellationToken.None);

        month.Series.Points.Should().HaveCount(3);
        month.Series.Points[0].PeriodStart.Should().Be(new DateOnly(2026, 6, 1));
        month.Series.Points[^1].PeriodStart.Should().Be(new DateOnly(2026, 8, 1));
    }

    [Fact]
    public async Task GetDashboard_PastPeriod_IsNotMarkedAsInProgress()
    {
        List<PnlLineRow> rows = new()
        {
            Row(new DateOnly(2026, 8, 5), revenue: 1000m, netRevenue: 900m, cost: 500m, ChannelA),
        };

        PnlReadStoreFake store = new(rows) { AppliesPeriodFilter = true };

        PnlMarginDashboardResponse response = await BuildHandler(store).Handle(
            new GetMarginDashboardQuery
            {
                Filter = BuildFilter(),
                AsOf = new DateOnly(2026, 9, 10),
            },
            CancellationToken.None);

        response.Margin.IsPartial.Should().BeFalse();
        response.Series.Points.Should().OnlyContain(point => !point.IsPartial);
    }

    [Fact]
    public async Task GetDashboard_EmptyPeriod_ReportsNoMarginAndZeroStructure()
    {
        PnlReadStoreFake store = new(new List<PnlLineRow>()) { AppliesPeriodFilter = true };

        PnlMarginDashboardResponse response = await BuildHandler(store).Handle(
            new GetMarginDashboardQuery { Filter = BuildFilter() },
            CancellationToken.None);

        response.Margin.Amount.Should().BeNull();
        response.Margin.CoveragePercent.Should().BeNull();
        response.Margin.Structure.RevenueAmount.Should().Be(0m);
        response.Channels.Should().BeEmpty();
        response.Series.Points.Should().ContainSingle();
        response.Series.Points.Should().OnlyContain(point => point.Margin == null && !point.IsComplete);
    }

    private static GetMarginDashboardQueryHandler BuildHandler(PnlReadStoreFake store)
    {
        return new GetMarginDashboardQueryHandler(
            store,
            BuildSettingsProvider().Object);
    }

    private static PnlQueryFilter BuildFilter()
    {
        return new PnlQueryFilter
        {
            From = new DateOnly(2026, 8, 1),
            To = new DateOnly(2026, 8, 31),
        };
    }

    private static PnlLineRow Row(
        DateOnly saleDate,
        decimal? revenue,
        decimal? netRevenue,
        decimal? cost,
        Guid channelId)
    {
        PnlLineRow row = PnlTestData.Row(saleDate, revenue, netRevenue, cost, channelId: channelId);
        return row;
    }

    private static Mock<ITenantSettingsProvider> BuildSettingsProvider()
    {
        Mock<ITenantSettingsProvider> provider = new Mock<ITenantSettingsProvider>();

        provider
            .Setup(p => p.GetAccountingSettingsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TenantAccountingSettings { Currency = "RUB", TimeZoneId = "UTC" });

        provider
            .Setup(p => p.GetTaxProfileHistoryAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TenantTaxProfileSnapshot>
            {
                new()
                {
                    Regime = Delobytes.App.Backend.Contracts.Accounting.TaxRegime.UsnIncome,
                    RatePercent = 6m,
                    Vat = Delobytes.App.Backend.Contracts.Accounting.VatType.None,
                    ValidFrom = new DateOnly(2026, 1, 1),
                },
            });

        return provider;
    }
}



