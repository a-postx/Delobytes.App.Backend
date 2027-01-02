using Delobytes.App.Backend.Finance.Application.Queries;
using Delobytes.App.Backend.Finance.Application.ReadModels;
using Delobytes.App.Backend.Finance.Domain.Entities;
using Delobytes.App.Backend.Finance.Domain.Enums;
using Delobytes.App.Backend.Tests.Application.Finance.Fakes;
using FluentAssertions;

namespace Delobytes.App.Backend.Tests.Application.Finance;

public class GetPnlPeriodsQueryHandlerTests
{
    [Fact]
    public async Task GetPeriods_BuildsMonthlyMatrixWithProratedOpexAndSeparateTotal()
    {
        Guid categoryId = Guid.NewGuid();
        Guid channelId = Guid.NewGuid();
        InMemoryPnlAggregateStore aggregateStore = new();

        foreach ((int month, int day) in new[] { (5, 10), (6, 10), (7, 10) })
        {
            DateOnly date = new(2026, month, day);
            aggregateStore.StoredAggregates.Add(BuildAggregate(date, channelId));
            aggregateStore.StoredTaxBuckets.Add(new PnlDailyTaxBucket
            {
                Id = Guid.NewGuid(),
                ChannelId = channelId,
                PeriodDate = date,
                Currency = "RUB",
                UsnRatePercent = 6m,
                VatRatePercent = 0m,
                Lines = 1,
                RevenueAmount = 1000m,
                UsnAmount = 60m,
            });
        }

        InMemoryPnlExpenseStore expenseStore = new();
        expenseStore.Categories.Add(new PnlExpenseCategory
        {
            Id = categoryId,
            Code = "RENT",
            Name = "Аренда",
        });
        expenseStore.Entries.Add(new PnlExpenseEntry
        {
            Id = Guid.NewGuid(),
            CategoryId = categoryId,
            ChannelId = null,
            Amount = 100m,
            Direction = PnlEntryDirection.Expense,
            Currency = "RUB",
            PeriodFrom = new DateOnly(2026, 5, 1),
            PeriodTo = new DateOnly(2026, 7, 31),
            DocumentDate = new DateOnly(2026, 5, 1),
        });

        GetPnlPeriodsQueryHandler handler = new(
            aggregateStore,
            new PnlReadStoreFake(Array.Empty<PnlLineRow>()),
            expenseStore,
            PnlTestData.SettingsProvider().Object);

        PnlPeriodsResponse response = await handler.Handle(
            new GetPnlPeriodsQuery
            {
                Filter = new PnlQueryFilter
                {
                    From = new DateOnly(2026, 5, 1),
                    To = new DateOnly(2026, 7, 31),
                },
                Granularity = PnlPeriodGranularity.Month,
            },
            CancellationToken.None);

        response.Periods.Should().HaveCount(3);
        response.Periods[0].PeriodStart.Should().Be(new DateOnly(2026, 5, 1));
        response.Periods[0].IncludedFrom.Should().Be(new DateOnly(2026, 5, 1));
        response.Periods[0].IncludedTo.Should().Be(new DateOnly(2026, 5, 31));
        response.Periods[0].IsPartial.Should().BeFalse();

        PnlPeriodMatrixRowView opex = response.Rows.Should().ContainSingle(row => row.Key == "opex").Subject;
        opex.Cells.Select(cell => cell.Amount).Should().Equal(-33.70m, -32.61m, -33.70m);
        opex.Total.Amount.Should().Be(-100m, "the total is computed over the whole range, not by summing rounded cells");

        PnlPeriodMatrixRowView netProfit = response.Rows.Should()
            .ContainSingle(row => row.Key == "netProfit")
            .Subject;
        netProfit.Total.Amount.Should().Be(920m);
        netProfit.Cells.Sum(cell => cell.Amount ?? 0m).Should().Be(920m - 0.01m);

        PnlPeriodMatrixRowView tax = response.Rows.Should().ContainSingle(row => row.Key == "tax").Subject;
        tax.Total.Amount.Should().Be(-180m);

        response.Series.Should().HaveCount(3);
        response.Series[0].OperatingProfitAmount.Should().Be(366.30m);
        response.Series[0].NetProfitAmount.Should().Be(306.30m);
    }

    private static PnlDailyAggregate BuildAggregate(DateOnly date, Guid channelId)
    {
        return new PnlDailyAggregate
        {
            Id = Guid.NewGuid(),
            ChannelId = channelId,
            PeriodDate = date,
            Currency = "RUB",
            Lines = 1,
            RevenueAmount = 1000m,
            NetRevenueAmount = 900m,
            ProductionCostAmount = 500m,
            EstimatedTax = 60m,
            Margin = 400m,
            MarginFromSalesAmount = 400m,
            RevenueWithMarginAmount = 1000m,
            ProductionCostWithMarginAmount = 500m,
            NetRevenueWithMarginAmount = 900m,
            QuantityOrdered = 1,
            QuantitySold = 1,
            LinesWithMargin = 1,
            CompletenessState = PnlLineCompleteness.Complete,
        };
    }
}
