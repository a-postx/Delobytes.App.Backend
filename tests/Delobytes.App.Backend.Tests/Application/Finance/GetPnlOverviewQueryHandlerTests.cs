using Delobytes.App.Backend.Contracts.Accounting;
using Delobytes.App.Backend.Finance.Application.Interfaces;
using Delobytes.App.Backend.Finance.Application.Models;
using Delobytes.App.Backend.Finance.Application.Queries;
using Delobytes.App.Backend.Finance.Application.ReadModels;
using Delobytes.App.Backend.Finance.Domain.Entities;
using Delobytes.App.Backend.Finance.Domain.Enums;
using Delobytes.App.Backend.Tests.Application.Finance.Fakes;
using FluentAssertions;
using Moq;

namespace Delobytes.App.Backend.Tests.Application.Finance;

/// <summary>
/// Tests for the overview handler: one fold serves every dimension of the page, the comparison
/// range is a second fold of its own, and a remark never counts a population the totals do not hold.
/// </summary>
public class GetPnlOverviewQueryHandlerTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid ChannelOne = Guid.NewGuid();
    private static readonly Guid ProductA = Guid.NewGuid();
    private static readonly Guid ProductB = Guid.NewGuid();

    [Fact]
    public async Task GetOverview_ReportsEveryDimensionFromOneFold()
    {
        PnlReadStoreFake store = new PnlReadStoreFake(BuildRows()) { AppliesPeriodFilter = true };

        PnlOverviewResponse response = await BuildHandler(store).Handle(
            new GetPnlOverviewQuery { Filter = BuildFilter() },
            CancellationToken.None);

        // The period is read once: totals, channels and products are different views of the same
        // snapshot, not three queries that may see different imports.
        store.SummaryReads.Should().Be(1);

        response.Totals!.RevenueAmount.Should().Be(2000m);
        response.Totals.Lines.Should().Be(4);
        response.Channels.Should().ContainSingle().Which.ChannelId.Should().Be(ChannelOne);
        response.Currency.Should().Be("RUB");

        // Two products and one unlinked group: the overview links to the product rows, so it
        // reports how many of them exist instead of carrying the rows themselves.
        response.ProductCount.Should().Be(2);
    }

    [Fact]
    public async Task GetOverview_ComparisonRange_IsASecondFoldOfItsOwn()
    {
        PnlReadStoreFake store = new PnlReadStoreFake(BuildRows()) { AppliesPeriodFilter = true };

        await BuildHandler(store).Handle(
            new GetPnlOverviewQuery
            {
                Filter = BuildFilter(),
                ComparisonFrom = new DateOnly(2026, 7, 1),
                ComparisonTo = new DateOnly(2026, 7, 31),
            },
            CancellationToken.None);

        // The comparison covers a different range, so it cannot be derived from the first fold.
        store.SummaryReads.Should().Be(2);
        store.LastFilter!.From.Should().Be(new DateOnly(2026, 7, 1));
    }

    [Fact]
    public async Task GetOverview_Attention_CountsOnlyThePopulationsTheTotalsHold()
    {
        PnlReadStoreFake store = new PnlReadStoreFake(BuildRows()) { AppliesPeriodFilter = true };

        PnlOverviewResponse response = await BuildHandler(store).Handle(
            new GetPnlOverviewQuery { Filter = BuildFilter() },
            CancellationToken.None);

        response.Totals!.OverdueLines.Should().Be(1);
        response.Totals.OverdueRevenueAmount.Should().Be(200m);

        response.Attention.Should().Contain(item =>
            item.Code == PnlOverviewAttentionCode.Overdue
            && item.Count == 1
            && item.Amount == 200m);

        // One product sells without a cost fact: its net revenue is unknown to the margin.
        response.Attention.Should().Contain(item =>
            item.Code == PnlOverviewAttentionCode.WithoutCost
            && item.Count == 1
            && item.Amount == 400m);

        // The line without a catalogue product is revenue the page shows but cannot name.
        response.Attention.Should().Contain(item =>
            item.Code == PnlOverviewAttentionCode.Unlinked
            && item.Count == 1
            && item.Amount == 300m);

        response.Attention.Should().NotContain(item => item.Code == PnlOverviewAttentionCode.Loss);
        response.Attention.Should().NotContain(item => item.Code == PnlOverviewAttentionCode.Currency);
    }

    [Fact]
    public async Task GetOverview_IncompletePeriodCoverage_WithholdsDeltasAndReportsTheGap()
    {
        // The channel's report covers the period through August 28 only: the last three days of
        // the range are expected but empty, so the period totals are the minimum known so far.
        PnlReadStoreFake store = new PnlReadStoreFake(BuildRows()) { AppliesPeriodFilter = true };
        store.ChannelCoverage = new[]
        {
            new PnlChannelCoverage { ChannelId = ChannelOne, CoveredThrough = new DateOnly(2026, 8, 28) },
        };

        PnlOverviewResponse response = await BuildHandler(store).Handle(
            new GetPnlOverviewQuery
            {
                Filter = BuildFilter(),
                ComparisonFrom = new DateOnly(2026, 7, 1),
                ComparisonTo = new DateOnly(2026, 7, 31),
            },
            CancellationToken.None);

        response.Coverage.IsComplete.Should().BeFalse();
        response.Coverage.UncoveredDays.Should().Be(3);
        response.Coverage.Days.Select(day => day.Date).Should().Equal(
            new DateOnly(2026, 8, 29),
            new DateOnly(2026, 8, 30),
            new DateOnly(2026, 8, 31));
        response.Coverage.CoveredThrough.Should().Be(new DateOnly(2026, 8, 28));
        response.Coverage.Channels.Should().ContainSingle()
            .Which.CoveredThrough.Should().Be(new DateOnly(2026, 8, 28));

        response.Kpis.Should().OnlyContain(kpi =>
            kpi.DeltaPercent == null && kpi.DeltaPoints == null);
        response.Margin.DeltaPercent.Should().BeNull();
        response.Statement!.Rows.Should().OnlyContain(row =>
            row.DeltaAmount == null && row.DeltaPercent == null);
    }

    [Fact]
    public async Task GetOverview_MarginDelta_StaysHiddenWhileTheCoverageIsTooLow()
    {
        // The comparison covers the whole revenue while the period covers a tenth of it: the two
        // margins describe different populations, so their change is not a change of one figure.
        List<PnlLineRow> rows = new()
        {
            Row(new DateOnly(2026, 7, 5), revenue: 1000m, netRevenue: 900m, cost: 500m, ChannelOne),
            Row(new DateOnly(2026, 8, 5), revenue: 1000m, netRevenue: 900m, cost: 500m, ChannelOne),
            Row(new DateOnly(2026, 8, 6), revenue: 9000m, netRevenue: 8000m, cost: null, ChannelOne),
        };

        PnlOverviewResponse response = await BuildHandler(new PnlReadStoreFake(rows) { AppliesPeriodFilter = true }).Handle(
            new GetPnlOverviewQuery
            {
                Filter = BuildFilter(),
                ComparisonFrom = new DateOnly(2026, 7, 1),
                ComparisonTo = new DateOnly(2026, 7, 31),
            },
            CancellationToken.None);

        response.Margin.CoveragePercent.Should().Be(10m);
        response.Margin.DeltaPercent.Should().BeNull();
        response.Margin.IsComplete.Should().BeFalse();
    }

    [Fact]
    public async Task GetOverview_Channels_AreOrderedByRevenueAndShareTheChannelRevenue()
    {
        Guid channelTwo = Guid.NewGuid();

        List<PnlLineRow> rows = new()
        {
            Row(new DateOnly(2026, 8, 1), revenue: 300m, netRevenue: 250m, cost: 150m, channelTwo),
            Row(new DateOnly(2026, 8, 1), revenue: 700m, netRevenue: 600m, cost: 400m, ChannelOne),
        };

        PnlOverviewResponse response = await BuildHandler(new PnlReadStoreFake(rows) { AppliesPeriodFilter = true }).Handle(
            new GetPnlOverviewQuery { Filter = BuildFilter() },
            CancellationToken.None);

        response.Channels.Should().HaveCount(2);
        response.Channels[0].ChannelId.Should().Be(ChannelOne);
        response.Channels[0].SharePercent.Should().Be(70m);
        response.Channels[0].DeductionsAmount.Should().Be(100m);
        response.Channels[0].DeductionsPercent.Should().Be(14.3m);
        response.Channels[1].SharePercent.Should().Be(30m);
    }

    [Fact]
    public async Task GetOverview_Buyout_IsMeasuredInPercentagePoints()
    {
        List<PnlLineRow> rows = new()
        {
            Row(new DateOnly(2026, 8, 1), revenue: 1000m, netRevenue: 900m, cost: 500m, ChannelOne, quantity: 4),
            Row(
                new DateOnly(2026, 8, 2),
                revenue: 500m,
                netRevenue: 400m,
                cost: 200m,
                ChannelOne,
                quantity: 2,
                returnedQuantity: 1),
        };

        PnlOverviewResponse response = await BuildHandler(new PnlReadStoreFake(rows) { AppliesPeriodFilter = true }).Handle(
            new GetPnlOverviewQuery { Filter = BuildFilter() },
            CancellationToken.None);

        PnlOverviewKpiView buyout = response.Kpis
            .Should().ContainSingle(kpi => kpi.Key == PnlOverviewKpiKey.Buyout).Subject;

        // Six units ordered, five sold: the share is a percentage, so its movement is in points.
        buyout.Value.Should().BeApproximately(5m / 6m * 100m, 0.0001m);
        buyout.PreviousValue.Should().BeNull();
        buyout.DeltaPoints.Should().BeNull();
        buyout.DeltaPercent.Should().BeNull();
    }

    [Fact]
    public async Task GetOverview_PeriodExpenses_AreReportedApartFromTheLineMargin()
    {
        Guid categoryId = Guid.NewGuid();
        InMemoryPnlExpenseStore expenses = new InMemoryPnlExpenseStore();

        expenses.Categories.Add(new PnlExpenseCategory
        {
            Id = categoryId,
            Code = "storage",
            Name = "Хранение",
            IsSystem = true,
            SortOrder = 10,
        });

        expenses.Entries.Add(new PnlExpenseEntry
        {
            Id = Guid.NewGuid(),
            CategoryId = categoryId,
            Amount = 620m,
            Direction = PnlEntryDirection.Expense,
            Currency = "RUB",
            DocumentDate = new DateOnly(2026, 8, 1),
            PeriodFrom = new DateOnly(2026, 8, 1),
            PeriodTo = new DateOnly(2026, 8, 31),
            Source = PnlExpenseSource.Manual,
        });

        expenses.Entries.Add(new PnlExpenseEntry
        {
            Id = Guid.NewGuid(),
            CategoryId = categoryId,
            Amount = 310m,
            Direction = PnlEntryDirection.Expense,
            Currency = "RUB",
            DocumentDate = new DateOnly(2026, 7, 1),
            PeriodFrom = new DateOnly(2026, 7, 1),
            PeriodTo = new DateOnly(2026, 7, 31),
            Source = PnlExpenseSource.Manual,
        });

        PnlOverviewResponse response = await BuildHandler(
                new PnlReadStoreFake(BuildRows()) { AppliesPeriodFilter = true },
                expenses)
            .Handle(
                new GetPnlOverviewQuery
                {
                    Filter = BuildFilter(),
                    ComparisonFrom = new DateOnly(2026, 7, 1),
                    ComparisonTo = new DateOnly(2026, 7, 31),
                },
                CancellationToken.None);

        response.PeriodExpenses.Should().NotBeNull();
        response.PeriodExpenses!.TotalAmount.Should().Be(620m);
        response.PeriodExpenses.PreviousTotalAmount.Should().Be(310m);
        response.PeriodExpenses.DeltaPercent.Should().Be(100m);
        response.PeriodExpenses.Categories.Should().ContainSingle();
        response.PeriodExpenses.Categories[0].Name.Should().Be("Хранение");
        response.PeriodExpenses.Categories[0].Amount.Should().Be(620m);

        // The line margin of the overview does not absorb a periodic expense.
        response.Totals!.Margin.Should().NotBeNull();
        response.Margin.Amount.Should().Be(response.Totals.Margin);
        response.PeriodExpenses.OperatingProfitAmount.Should().Be(
            response.Margin.Amount!.Value - response.PeriodExpenses.TotalAmount);
        response.PeriodExpenses.PreviousOperatingProfitAmount.Should().BeNull();
        response.PeriodExpenses.OperatingProfitDeltaPercent.Should().BeNull();
    }

    [Fact]
    public async Task GetOverview_OperatingProfit_IsContributionMarginMinusPeriodExpenses()
    {
        Guid categoryId = Guid.NewGuid();
        InMemoryPnlExpenseStore expenses = new InMemoryPnlExpenseStore();

        expenses.Categories.Add(new PnlExpenseCategory
        {
            Id = categoryId,
            Code = "storage",
            Name = "Хранение",
            IsSystem = true,
            SortOrder = 10,
        });

        expenses.Entries.Add(new PnlExpenseEntry
        {
            Id = Guid.NewGuid(),
            CategoryId = categoryId,
            Amount = 620m,
            Direction = PnlEntryDirection.Expense,
            Currency = "RUB",
            DocumentDate = new DateOnly(2026, 8, 1),
            PeriodFrom = new DateOnly(2026, 8, 1),
            PeriodTo = new DateOnly(2026, 8, 31),
            Source = PnlExpenseSource.Manual,
        });

        expenses.Entries.Add(new PnlExpenseEntry
        {
            Id = Guid.NewGuid(),
            CategoryId = categoryId,
            Amount = 310m,
            Direction = PnlEntryDirection.Expense,
            Currency = "RUB",
            DocumentDate = new DateOnly(2026, 7, 1),
            PeriodFrom = new DateOnly(2026, 7, 1),
            PeriodTo = new DateOnly(2026, 7, 31),
            Source = PnlExpenseSource.Manual,
        });

        List<PnlLineRow> rows = new()
        {
            Row(new DateOnly(2026, 8, 5), revenue: 2000m, netRevenue: 1800m, cost: 500m, ChannelOne),
            Row(new DateOnly(2026, 7, 5), revenue: 1000m, netRevenue: 900m, cost: 500m, ChannelOne),
        };

        PnlOverviewResponse response = await BuildHandler(
                new PnlReadStoreFake(rows) { AppliesPeriodFilter = true },
                expenses)
            .Handle(
                new GetPnlOverviewQuery
                {
                    Filter = BuildFilter(),
                    ComparisonFrom = new DateOnly(2026, 7, 1),
                    ComparisonTo = new DateOnly(2026, 7, 31),
                },
                CancellationToken.None);

        response.Margin.Amount.Should().Be(1300m);
        response.PeriodExpenses.Should().NotBeNull();
        response.PeriodExpenses!.TotalAmount.Should().Be(620m);
        response.PeriodExpenses.OperatingProfitAmount.Should().Be(680m);

        response.PreviousTotals!.Margin.Should().Be(400m);
        response.PeriodExpenses.PreviousTotalAmount.Should().Be(310m);
        response.PeriodExpenses.PreviousOperatingProfitAmount.Should().Be(90m);
        response.PeriodExpenses.OperatingProfitDeltaPercent.Should().Be(655.6m);
    }

    [Fact]
    public async Task GetOverview_OperatingProfitDelta_IsComputedWhenPreviousMarginIsZero()
    {
        Guid categoryId = Guid.NewGuid();
        InMemoryPnlExpenseStore expenses = new InMemoryPnlExpenseStore();

        expenses.Categories.Add(new PnlExpenseCategory
        {
            Id = categoryId,
            Code = "storage",
            Name = "Хранение",
            IsSystem = true,
            SortOrder = 10,
        });

        expenses.Entries.Add(new PnlExpenseEntry
        {
            Id = Guid.NewGuid(),
            CategoryId = categoryId,
            Amount = 620m,
            Direction = PnlEntryDirection.Expense,
            Currency = "RUB",
            DocumentDate = new DateOnly(2026, 8, 1),
            PeriodFrom = new DateOnly(2026, 8, 1),
            PeriodTo = new DateOnly(2026, 8, 31),
            Source = PnlExpenseSource.Manual,
        });

        expenses.Entries.Add(new PnlExpenseEntry
        {
            Id = Guid.NewGuid(),
            CategoryId = categoryId,
            Amount = 310m,
            Direction = PnlEntryDirection.Expense,
            Currency = "RUB",
            DocumentDate = new DateOnly(2026, 7, 1),
            PeriodFrom = new DateOnly(2026, 7, 1),
            PeriodTo = new DateOnly(2026, 7, 31),
            Source = PnlExpenseSource.Manual,
        });

        List<PnlLineRow> rows = new()
        {
            Row(new DateOnly(2026, 8, 5), revenue: 2000m, netRevenue: 1800m, cost: 500m, ChannelOne),
            Row(new DateOnly(2026, 7, 5), revenue: 1000m, netRevenue: 900m, cost: 900m, ChannelOne),
        };

        PnlOverviewResponse response = await BuildHandler(
                new PnlReadStoreFake(rows) { AppliesPeriodFilter = true },
                expenses)
            .Handle(
                new GetPnlOverviewQuery
                {
                    Filter = BuildFilter(),
                    ComparisonFrom = new DateOnly(2026, 7, 1),
                    ComparisonTo = new DateOnly(2026, 7, 31),
                },
                CancellationToken.None);

        // The previous margin is zero, so its percentage change is undefined; operating profit
        // still has both sides and must report its own delta.
        response.Margin.Amount.Should().Be(1300m);
        response.Margin.PreviousAmount.Should().Be(0m);
        response.Margin.DeltaPercent.Should().BeNull();

        response.PeriodExpenses!.OperatingProfitAmount.Should().Be(680m);
        response.PeriodExpenses.PreviousOperatingProfitAmount.Should().Be(-310m);
        response.PeriodExpenses.OperatingProfitDeltaPercent.Should().Be(319.4m);
    }

    [Fact]
    public async Task GetOverview_ProductScope_HidesPeriodExpensesAndOperatingProfit()
    {
        InMemoryPnlExpenseStore expenses = new InMemoryPnlExpenseStore();
        Guid categoryId = Guid.NewGuid();

        expenses.Categories.Add(new PnlExpenseCategory
        {
            Id = categoryId,
            Code = "storage",
            Name = "Хранение",
            IsSystem = true,
            SortOrder = 10,
        });

        expenses.Entries.Add(new PnlExpenseEntry
        {
            Id = Guid.NewGuid(),
            CategoryId = categoryId,
            Amount = 620m,
            Direction = PnlEntryDirection.Expense,
            Currency = "RUB",
            DocumentDate = new DateOnly(2026, 8, 1),
            PeriodFrom = new DateOnly(2026, 8, 1),
            PeriodTo = new DateOnly(2026, 8, 31),
            Source = PnlExpenseSource.Manual,
        });

        PnlQueryFilter[] filters =
        {
            new() { From = new DateOnly(2026, 8, 1), To = new DateOnly(2026, 8, 31), ProductId = ProductA },
            new() { From = new DateOnly(2026, 8, 1), To = new DateOnly(2026, 8, 31), ProductIds = new[] { ProductA } },
            new()
            {
                From = new DateOnly(2026, 8, 1),
                To = new DateOnly(2026, 8, 31),
                ChannelProductId = Guid.NewGuid(),
            },
        };

        foreach (PnlQueryFilter filter in filters)
        {
            PnlOverviewResponse response = await BuildHandler(
                    new PnlReadStoreFake(BuildRows()) { AppliesPeriodFilter = true },
                    expenses)
                .Handle(new GetPnlOverviewQuery { Filter = filter }, CancellationToken.None);

            response.PeriodExpenses.Should().BeNull();
        }
    }

    [Fact]
    public async Task GetOverview_EmptyProductIds_IsNotAProductScope()
    {
        InMemoryPnlExpenseStore expenses = new InMemoryPnlExpenseStore();
        Guid categoryId = Guid.NewGuid();

        expenses.Categories.Add(new PnlExpenseCategory
        {
            Id = categoryId,
            Code = "storage",
            Name = "Хранение",
            IsSystem = true,
            SortOrder = 10,
        });

        expenses.Entries.Add(new PnlExpenseEntry
        {
            Id = Guid.NewGuid(),
            CategoryId = categoryId,
            Amount = 620m,
            Direction = PnlEntryDirection.Expense,
            Currency = "RUB",
            DocumentDate = new DateOnly(2026, 8, 1),
            PeriodFrom = new DateOnly(2026, 8, 1),
            PeriodTo = new DateOnly(2026, 8, 31),
            Source = PnlExpenseSource.Manual,
        });

        PnlQueryFilter filter = new()
        {
            From = new DateOnly(2026, 8, 1),
            To = new DateOnly(2026, 8, 31),
            ProductIds = Array.Empty<Guid>(),
        };

        PnlOverviewResponse response = await BuildHandler(
                new PnlReadStoreFake(BuildRows()) { AppliesPeriodFilter = true },
                expenses)
            .Handle(new GetPnlOverviewQuery { Filter = filter }, CancellationToken.None);

        response.PeriodExpenses.Should().NotBeNull();
        response.PeriodExpenses!.TotalAmount.Should().Be(620m);
    }

    [Fact]
    public async Task GetOverview_Taxes_AreSplitByKindWithBasesAndNetProfit()
    {
        InMemoryPnlExpenseStore expenses = BuildExpenses(
            Guid.NewGuid(),
            amount: 620m,
            from: new DateOnly(2026, 8, 1),
            to: new DateOnly(2026, 8, 31));

        PnlOverviewResponse response = await BuildHandler(
                new PnlReadStoreFake(BuildRows()) { AppliesPeriodFilter = true },
                expenses,
                SingleProfile(6m, VatType.Five, new DateOnly(2026, 1, 1)))
            .Handle(new GetPnlOverviewQuery { Filter = BuildFilter() }, CancellationToken.None);

        response.Taxes.HasTaxProfile.Should().BeTrue();
        response.Taxes.IsComplete.Should().BeTrue();
        response.Taxes.CoveragePercent.Should().Be(100m);
        response.Taxes.TotalTaxAmount.Should().Be(209.53m);
        response.Taxes.Lines.Should().HaveCount(2);

        // 2 000 gross contains 95.24 VAT; USN is 6% of 1 904.76.
        response.Taxes.Lines[0].Kind.Should().Be(PnlTaxKind.UsnIncome);
        response.Taxes.Lines[0].RatePercent.Should().Be(6m);
        response.Taxes.Lines[0].BaseAmount.Should().Be(1904.76m);
        response.Taxes.Lines[0].Amount.Should().Be(114.29m);
        response.Taxes.Lines[1].Kind.Should().Be(PnlTaxKind.Vat);
        response.Taxes.Lines[1].RatePercent.Should().Be(5m);
        response.Taxes.Lines[1].BaseAmount.Should().Be(2000m);
        response.Taxes.Lines[1].Amount.Should().Be(95.24m);

        // Margin 410 minus expenses 620 gives −210 of operating profit; after taxes −419.53.
        response.PeriodExpenses!.OperatingProfitAmount.Should().Be(-210m);
        response.NetProfit.Should().NotBeNull();
        response.NetProfit!.Amount.Should().Be(-419.53m);
        response.NetProfit.MarginPercent.Should().Be(-21m);
        response.NetProfit.IsComplete.Should().BeFalse();
    }

    [Fact]
    public async Task GetOverview_Taxes_WithoutAProfileReportsNoTaxesAndNoNetProfit()
    {
        PnlOverviewResponse response = await BuildHandler(
                new PnlReadStoreFake(BuildRows()) { AppliesPeriodFilter = true })
            .Handle(new GetPnlOverviewQuery { Filter = BuildFilter() }, CancellationToken.None);

        response.Taxes.HasTaxProfile.Should().BeFalse();
        response.Taxes.Lines.Should().BeEmpty();
        response.Taxes.TotalTaxAmount.Should().BeNull();
        response.Taxes.CoveragePercent.Should().BeNull();
        response.Taxes.IsComplete.Should().BeFalse();
        response.NetProfit.Should().BeNull();
    }

    [Fact]
    public async Task GetOverview_Taxes_ReportCoverageWhenTheProfileStartsMidPeriod()
    {
        PnlOverviewResponse response = await BuildHandler(
                new PnlReadStoreFake(BuildRows()) { AppliesPeriodFilter = true },
                taxProfiles: SingleProfile(6m, VatType.None, new DateOnly(2026, 8, 3)))
            .Handle(new GetPnlOverviewQuery { Filter = BuildFilter() }, CancellationToken.None);

        // Only the 3 and 4 August lines (500 of 2 000 revenue) resolve the profile.
        response.Taxes.HasTaxProfile.Should().BeTrue();
        response.Taxes.CoveragePercent.Should().Be(25m);
        response.Taxes.IsComplete.Should().BeFalse();
        response.Taxes.TotalTaxAmount.Should().Be(30m);
        response.Taxes.Lines.Should().ContainSingle();
        response.Taxes.Lines[0].Kind.Should().Be(PnlTaxKind.UsnIncome);
        response.Taxes.Lines[0].RatePercent.Should().Be(6m);
        response.Taxes.Lines[0].BaseAmount.Should().Be(500m);
        response.Taxes.Lines[0].Amount.Should().Be(30m);

        response.NetProfit.Should().NotBeNull();
        response.NetProfit!.Amount.Should().Be(380m);
        response.NetProfit.IsComplete.Should().BeFalse();
    }

    [Fact]
    public async Task GetOverview_Statement_BuildsOrderedRowsWithSharesAndComparison()
    {
        Guid storageId = Guid.NewGuid();
        Guid adsId = Guid.NewGuid();
        Guid transportId = Guid.NewGuid();
        InMemoryPnlExpenseStore expenses = new();

        foreach ((Guid id, string name, int order) in new[]
                 {
                     (storageId, "Хранение", 10),
                     (adsId, "Реклама", 20),
                     (transportId, "Транспорт", 30),
                 })
        {
            expenses.Categories.Add(new PnlExpenseCategory
            {
                Id = id,
                Code = name,
                Name = name,
                IsSystem = false,
                SortOrder = order,
            });
        }

        AddExpense(expenses, storageId, 100m, new DateOnly(2026, 8, 1), new DateOnly(2026, 8, 31));
        AddExpense(expenses, adsId, 60m, new DateOnly(2026, 8, 1), new DateOnly(2026, 8, 31));
        AddExpense(expenses, storageId, 80m, new DateOnly(2026, 7, 1), new DateOnly(2026, 7, 31));
        AddExpense(expenses, transportId, 30m, new DateOnly(2026, 7, 1), new DateOnly(2026, 7, 31));

        List<PnlLineRow> rows = new()
        {
            Row(
                new DateOnly(2026, 8, 1),
                revenue: 1600m,
                netRevenue: 1240m,
                cost: 700m,
                ChannelOne,
                commission: -320m,
                acquiring: -30m,
                deliveryFee: -40m,
                refund: -10m,
                compensation: 50m,
                penalty: -10m),
            Row(
                new DateOnly(2026, 7, 1),
                revenue: 1000m,
                netRevenue: 800m,
                cost: 500m,
                ChannelOne,
                commission: -180m,
                acquiring: -20m,
                deliveryFee: -30m,
                refund: -10m,
                compensation: 50m,
                penalty: -10m),
        };

        PnlOverviewResponse response = await BuildHandler(
                new PnlReadStoreFake(rows) { AppliesPeriodFilter = true },
                expenses,
                SingleProfile(6m, VatType.None, new DateOnly(2026, 1, 1)))
            .Handle(
                new GetPnlOverviewQuery
                {
                    Filter = BuildFilter(),
                    ComparisonFrom = new DateOnly(2026, 7, 1),
                    ComparisonTo = new DateOnly(2026, 7, 31),
                },
                CancellationToken.None);

        response.Statement.Should().NotBeNull();
        List<PnlStatementRowView> statementRows = response.Statement!.Rows;

        statementRows.Should().HaveCount(17);
        statementRows[0].Key.Should().Be("revenue");
        statementRows[0].Kind.Should().Be(PnlStatementRowKind.Group);
        statementRows[0].Amount.Should().Be(1600m);
        statementRows[0].PreviousAmount.Should().Be(1000m);
        statementRows[0].DeltaAmount.Should().Be(600m);
        statementRows[0].DeltaPercent.Should().Be(60m);
        statementRows[0].ShareOfRevenue.Should().Be(100m);
        statementRows[0].Effect.Should().Be(PnlStatementRowEffect.Favourable);

        PnlStatementRowView commission = statementRows.Single(row => row.Key == "commission");
        commission.Kind.Should().Be(PnlStatementRowKind.Detail);
        commission.ParentKey.Should().Be("revenue");
        commission.Amount.Should().Be(-320m);
        commission.PreviousAmount.Should().Be(-180m);
        commission.DeltaAmount.Should().Be(140m);
        commission.DeltaPercent.Should().Be(77.8m);
        commission.Effect.Should().Be(PnlStatementRowEffect.Unfavourable);
        commission.ShareOfRevenue.Should().Be(-20m);

        PnlStatementRowView productionCost = statementRows.Single(row => row.Key == "productionCost");
        productionCost.Amount.Should().Be(-700m);
        productionCost.PreviousAmount.Should().Be(-500m);
        productionCost.DeltaAmount.Should().Be(200m);
        productionCost.DeltaPercent.Should().Be(40m);
        productionCost.Effect.Should().Be(PnlStatementRowEffect.Unfavourable);

        PnlStatementRowView margin = statementRows.Single(row => row.Key == "margin");
        margin.Kind.Should().Be(PnlStatementRowKind.Total);
        margin.Amount.Should().Be(540m);
        margin.PreviousAmount.Should().Be(300m);
        margin.DeltaAmount.Should().Be(240m);
        margin.DeltaPercent.Should().Be(80m);
        margin.Effect.Should().Be(PnlStatementRowEffect.Favourable);

        PnlStatementRowView opex = statementRows.Single(row => row.Key == "opex");
        opex.Kind.Should().Be(PnlStatementRowKind.Group);
        opex.Amount.Should().Be(-160m);
        opex.PreviousAmount.Should().Be(-110m);
        opex.DeltaAmount.Should().Be(50m);
        opex.DeltaPercent.Should().Be(45.5m);
        opex.Effect.Should().Be(PnlStatementRowEffect.Unfavourable);

        PnlStatementRowView storage = statementRows.Single(row => row.Name == "Хранение");
        storage.Key.Should().StartWith("opex:");
        storage.ParentKey.Should().Be("opex");
        storage.Amount.Should().Be(-100m);
        storage.PreviousAmount.Should().Be(-80m);
        storage.DeltaAmount.Should().Be(20m);
        storage.DeltaPercent.Should().Be(25m);
        storage.Effect.Should().Be(PnlStatementRowEffect.Unfavourable);

        PnlStatementRowView ads = statementRows.Single(row => row.Name == "Реклама");
        ads.Amount.Should().Be(-60m);
        ads.PreviousAmount.Should().Be(0m);
        ads.DeltaAmount.Should().Be(60m);
        ads.DeltaPercent.Should().BeNull();
        ads.Effect.Should().Be(PnlStatementRowEffect.Unfavourable);

        PnlStatementRowView transport = statementRows.Single(row => row.Name == "Транспорт");
        transport.Amount.Should().Be(0m);
        transport.PreviousAmount.Should().Be(-30m);
        transport.DeltaAmount.Should().Be(-30m);
        transport.DeltaPercent.Should().Be(-100m);
        transport.Effect.Should().Be(PnlStatementRowEffect.Favourable);

        PnlStatementRowView operatingProfit = statementRows.Single(row => row.Key == "operatingProfit");
        operatingProfit.Amount.Should().Be(380m);
        operatingProfit.PreviousAmount.Should().Be(190m);
        operatingProfit.DeltaAmount.Should().Be(190m);
        operatingProfit.Effect.Should().Be(PnlStatementRowEffect.Favourable);

        PnlStatementRowView tax = statementRows.Single(row => row.Key == "tax");
        tax.Amount.Should().Be(-96m);
        tax.PreviousAmount.Should().Be(-60m);
        tax.DeltaAmount.Should().Be(36m);
        tax.DeltaPercent.Should().Be(60m);
        tax.Effect.Should().Be(PnlStatementRowEffect.Unfavourable);

        PnlStatementRowView netProfit = statementRows[^1];
        netProfit.Key.Should().Be("netProfit");
        netProfit.Kind.Should().Be(PnlStatementRowKind.Result);
        netProfit.Amount.Should().Be(284m);
        netProfit.PreviousAmount.Should().Be(130m);
        netProfit.DeltaAmount.Should().Be(154m);
        netProfit.DeltaPercent.Should().Be(118.5m);
        netProfit.Effect.Should().Be(PnlStatementRowEffect.Favourable);
        netProfit.ShareOfRevenue.Should().Be(17.8m);

        response.PeriodExpenses!.Categories
            .Should().Contain(item => item.Name == "Хранение" && item.PreviousAmount == 80m);
    }

    [Fact]
    public async Task GetOverview_Statement_WithoutComparisonHasNoDeltasAndSkipsUnreportedComponents()
    {
        PnlOverviewResponse response = await BuildHandler(
                new PnlReadStoreFake(BuildRows()) { AppliesPeriodFilter = true })
            .Handle(new GetPnlOverviewQuery { Filter = BuildFilter() }, CancellationToken.None);

        response.Statement.Should().NotBeNull();
        List<PnlStatementRowView> rows = response.Statement!.Rows;

        PnlStatementRowView revenue = rows.Single(row => row.Key == "revenue");
        revenue.Amount.Should().Be(2000m);
        revenue.PreviousAmount.Should().BeNull();
        revenue.DeltaAmount.Should().BeNull();
        revenue.DeltaPercent.Should().BeNull();
        revenue.Effect.Should().Be(PnlStatementRowEffect.Neutral);
        revenue.ShareOfRevenue.Should().Be(100m);

        rows.Should().NotContain(row => row.Key == "commission");
        rows.Should().ContainSingle(row => row.Key == "netProfit")
            .Which.Kind.Should().Be(PnlStatementRowKind.Result);
    }

    private static void AddExpense(
        InMemoryPnlExpenseStore expenses,
        Guid categoryId,
        decimal amount,
        DateOnly from,
        DateOnly to)
    {
        expenses.Entries.Add(new PnlExpenseEntry
        {
            Id = Guid.NewGuid(),
            CategoryId = categoryId,
            Amount = amount,
            Direction = PnlEntryDirection.Expense,
            Currency = "RUB",
            DocumentDate = from,
            PeriodFrom = from,
            PeriodTo = to,
            Source = PnlExpenseSource.Manual,
        });
    }

    private static GetPnlOverviewQueryHandler BuildHandler(
        PnlReadStoreFake store,
        IPnlExpenseStore? expenseStore = null,
        IReadOnlyList<TenantTaxProfileSnapshot>? taxProfiles = null)
    {
        return new GetPnlOverviewQueryHandler(
            store,
            expenseStore ?? new InMemoryPnlExpenseStore(),
            BuildSettingsProvider(taxProfiles).Object,
            new Delobytes.Testing.FixedTimeProvider(new DateTimeOffset(2026, 9, 15, 12, 0, 0, TimeSpan.Zero)));
    }

    private static InMemoryPnlExpenseStore BuildExpenses(Guid categoryId, decimal amount, DateOnly from, DateOnly to)
    {
        InMemoryPnlExpenseStore expenses = new();

        expenses.Categories.Add(new PnlExpenseCategory
        {
            Id = categoryId,
            Code = "storage",
            Name = "Хранение",
            IsSystem = true,
            SortOrder = 10,
        });

        expenses.Entries.Add(new PnlExpenseEntry
        {
            Id = Guid.NewGuid(),
            CategoryId = categoryId,
            Amount = amount,
            Direction = PnlEntryDirection.Expense,
            Currency = "RUB",
            DocumentDate = from,
            PeriodFrom = from,
            PeriodTo = to,
            Source = PnlExpenseSource.Manual,
        });

        return expenses;
    }

    private static List<TenantTaxProfileSnapshot> SingleProfile(
        decimal ratePercent,
        VatType vat,
        DateOnly validFrom)
    {
        return new List<TenantTaxProfileSnapshot>
        {
            new()
            {
                Regime = TaxRegime.UsnIncome,
                RatePercent = ratePercent,
                Vat = vat,
                ValidFrom = validFrom,
            },
        };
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
            Row(new DateOnly(2026, 8, 1), revenue: 1000m, netRevenue: 800m, cost: 500m, ChannelOne, productId: ProductA),
            Row(new DateOnly(2026, 8, 2), revenue: 500m, netRevenue: 400m, cost: null, ChannelOne, productId: ProductB),
            Row(new DateOnly(2026, 8, 3), revenue: 300m, netRevenue: 300m, cost: 250m, ChannelOne),
            Row(
                new DateOnly(2026, 8, 4),
                revenue: 200m,
                netRevenue: 160m,
                cost: 100m,
                ChannelOne,
                productId: ProductA,
                completeness: PnlLineCompleteness.Overdue),
        };
    }

    private static PnlLineRow Row(
        DateOnly? saleDate,
        decimal? revenue,
        decimal? netRevenue,
        decimal? cost,
        Guid? channelId,
        Guid? productId = null,
        bool costComplete = true,
        PnlLineCompleteness completeness = PnlLineCompleteness.Complete,
        int quantity = 1,
        int returnedQuantity = 0,
        decimal? commission = null,
        decimal? acquiring = null,
        decimal? deliveryFee = null,
        decimal? refund = null,
        decimal? compensation = null,
        decimal? penalty = null)
    {
        int soldUnits = Math.Max(0, quantity - returnedQuantity);
        decimal? unitCost = cost.HasValue && soldUnits > 0 ? cost.Value / soldUnits : null;

        return new PnlLineRow
        {
            OrderLineId = Guid.NewGuid(),
            ExternalOrderId = "order-" + Guid.NewGuid(),
            ExternalProductId = "sku-" + Guid.NewGuid(),
            OrderDate = new DateTimeOffset(2026, 8, 1, 12, 0, 0, TimeSpan.Zero),
            ChannelId = channelId,
            ProductId = productId,
            Currency = "RUB",
            SaleDate = saleDate,
            PeriodDate = saleDate,
            State = saleDate.HasValue ? PnlLineState.Calculated : PnlLineState.NotCalculated,
            Quantity = quantity,
            ReturnedQuantity = returnedQuantity,
            RevenueAmount = revenue,
            CommissionAmount = commission,
            AcquiringAmount = acquiring,
            DeliveryFeeAmount = deliveryFee,
            RefundAmount = refund,
            CompensationAmount = compensation,
            PenaltyAmount = penalty,
            NetRevenueAmount = netRevenue,
            ProductionCostAmount = cost,
            ControlDifferenceAmount = 0m,
            ProductionCostIsComplete = cost.HasValue ? costComplete : null,
            CostStatus = OrderLineCostStatus.Resolved,
            CompletenessState = completeness,
        };
    }

    private static Mock<ITenantSettingsProvider> BuildSettingsProvider(
        IReadOnlyList<TenantTaxProfileSnapshot>? taxProfiles = null)
    {
        Mock<ITenantSettingsProvider> provider = new Mock<ITenantSettingsProvider>();

        provider
            .Setup(p => p.GetAccountingSettingsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TenantAccountingSettings { Currency = "RUB", TimeZoneId = "UTC" });

        provider
            .Setup(p => p.GetTaxProfileHistoryAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(taxProfiles ?? new List<TenantTaxProfileSnapshot>());

        return provider;
    }
}
