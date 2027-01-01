using Delobytes.App.Backend.Contracts.Accounting;
using Delobytes.App.Backend.Finance.Application.Aggregation;
using Delobytes.App.Backend.Finance.Application.Queries;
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
/// The grouped SQL summary on real PostgreSQL must produce the same rows as folding the line stream
/// into <see cref="PnlSummaryGroup"/>: every money sum, coverage part, completeness state and tax
/// layer, for every axis, granularity and filter.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class PnlReadStoreSummaryAggregationTests : PostgresTestBase
{
    private static readonly Guid TenantId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid ChannelOne = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid ChannelTwo = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid ProductOne = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
    private static readonly Guid ProductTwo = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");
    private static readonly Guid ChannelProductOne = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee");
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public PnlReadStoreSummaryAggregationTests(PostgresFixture fixture)
        : base(fixture)
    {
    }

    [Fact]
    public async Task GetSummaryGroupsAsync_MatchesTheLineFoldForEveryAxisAndGranularity()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        await SeedAsync(cancellationToken);

        TaxProfileTimeline timeline = DefaultTimeline();
        PnlLineFilter filter = new()
        {
            From = new DateOnly(2026, 1, 1),
            To = new DateOnly(2026, 3, 31),
        };
        PnlSummaryGroupBy[] axes =
        {
            PnlSummaryGroupBy.None,
            PnlSummaryGroupBy.Channel,
            PnlSummaryGroupBy.Product,
        };

        await using FinanceDbContext context = PostgresContextFactory.Finance(ConnectionString, TenantId);
        PnlReadStore store = new(context, new TestTenantContext(TenantId));

        foreach (PnlPeriodGranularity granularity in new[]
                 {
                     PnlPeriodGranularity.Day,
                     PnlPeriodGranularity.Week,
                     PnlPeriodGranularity.Month,
                     PnlPeriodGranularity.Total,
                 })
        {
            IReadOnlyDictionary<PnlSummaryGroupBy, List<PnlSummaryGroup>> actual =
                await store.GetSummaryGroupsAsync("RUB", filter, axes, granularity, timeline, cancellationToken);
            IReadOnlyDictionary<PnlSummaryGroupBy, List<PnlSummaryGroup>> expected =
                await FoldFromStreamAsync(
                    store,
                    "RUB",
                    filter,
                    axes,
                    granularity,
                    timeline,
                    cancellationToken);

            foreach (PnlSummaryGroupBy axis in axes)
            {
                AssertAxisMatches(actual, expected, axis, granularity, filter);
            }
        }
    }

    [Fact]
    public async Task GetSummaryGroupsAsync_AppliesFiltersLikeTheLineStream()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        await SeedAsync(cancellationToken);

        TaxProfileTimeline timeline = DefaultTimeline();
        PnlLineFilter[] filters =
        {
            new() { ChannelId = ChannelOne },
            new() { ProductId = ProductOne },
            new() { ProductIds = new[] { ProductOne, ProductTwo } },
            new() { ChannelProductId = ChannelProductOne },
            new() { State = PnlLineState.Calculated },
            new()
            {
                CompletenessStates = new[]
                {
                    PnlLineCompleteness.Complete,
                    PnlLineCompleteness.ClosedWithException,
                },
            },
            new()
            {
                From = new DateOnly(2026, 2, 1),
                To = new DateOnly(2026, 2, 28),
            },
            new()
            {
                From = new DateOnly(2026, 3, 30),
                To = new DateOnly(2026, 3, 31),
            },
        };

        await using FinanceDbContext context = PostgresContextFactory.Finance(ConnectionString, TenantId);
        PnlReadStore store = new(context, new TestTenantContext(TenantId));

        foreach (PnlLineFilter filter in filters)
        {
            foreach (PnlSummaryGroupBy axis in new[]
                     {
                         PnlSummaryGroupBy.None,
                         PnlSummaryGroupBy.Channel,
                         PnlSummaryGroupBy.Product,
                     })
            {
                PnlSummaryGroupBy[] axes = { axis };

                IReadOnlyDictionary<PnlSummaryGroupBy, List<PnlSummaryGroup>> actual =
                    await store.GetSummaryGroupsAsync(
                        "RUB",
                        filter,
                        axes,
                        PnlPeriodGranularity.Total,
                        timeline,
                        cancellationToken);
                IReadOnlyDictionary<PnlSummaryGroupBy, List<PnlSummaryGroup>> expected =
                    await FoldFromStreamAsync(
                        store,
                        "RUB",
                        filter,
                        axes,
                        PnlPeriodGranularity.Total,
                        timeline,
                        cancellationToken);

                AssertAxisMatches(actual, expected, axis, PnlPeriodGranularity.Total, filter);
            }
        }
    }

    [Fact]
    public async Task GetSummaryGroupsAsync_ResolvesTheTaxProfileBySaleDate()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        await SeedAsync(cancellationToken);

        TaxProfileTimeline timeline = new(new List<TenantTaxProfileSnapshot>
        {
            new()
            {
                Regime = TaxRegime.UsnIncome,
                RatePercent = 10m,
                Vat = VatType.None,
                ValidFrom = new DateOnly(2025, 1, 1),
            },
            new()
            {
                Regime = TaxRegime.UsnIncome,
                RatePercent = 6m,
                Vat = VatType.Five,
                ValidFrom = new DateOnly(2026, 2, 1),
            },
        });
        PnlLineFilter filter = new()
        {
            From = new DateOnly(2026, 1, 1),
            To = new DateOnly(2026, 3, 31),
        };
        PnlSummaryGroupBy[] axes =
        {
            PnlSummaryGroupBy.None,
            PnlSummaryGroupBy.Channel,
            PnlSummaryGroupBy.Product,
        };

        await using FinanceDbContext context = PostgresContextFactory.Finance(ConnectionString, TenantId);
        PnlReadStore store = new(context, new TestTenantContext(TenantId));

        foreach (PnlPeriodGranularity granularity in new[]
                 {
                     PnlPeriodGranularity.Month,
                     PnlPeriodGranularity.Total,
                 })
        {
            IReadOnlyDictionary<PnlSummaryGroupBy, List<PnlSummaryGroup>> actual =
                await store.GetSummaryGroupsAsync("RUB", filter, axes, granularity, timeline, cancellationToken);
            IReadOnlyDictionary<PnlSummaryGroupBy, List<PnlSummaryGroup>> expected =
                await FoldFromStreamAsync(
                    store,
                    "RUB",
                    filter,
                    axes,
                    granularity,
                    timeline,
                    cancellationToken);

            foreach (PnlSummaryGroupBy axis in axes)
            {
                AssertAxisMatches(actual, expected, axis, granularity, filter);
            }

            if (granularity == PnlPeriodGranularity.Total)
            {
                PnlSummaryRowView totals = Project(actual, PnlSummaryGroupBy.None, granularity, filter)
                    .Should().ContainSingle().Subject;

                // January lines carry the old profile (10% without VAT), February and March lines
                // carry the new one (6% with 5% VAT on a base divisible by 105), and the non-sale
                // line pays zero tax whatever the profile is.
                totals.EstimatedTax.Should().Be(490m);
                totals.TaxAdjustedMargin.Should().Be(2345m);
            }
        }
    }

    [Fact]
    public async Task GetSummaryGroupsAsync_OpenRange_SkipsLinesWithoutAPeriodDate()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        await SeedAsync(cancellationToken);

        TaxProfileTimeline timeline = DefaultTimeline();
        PnlLineFilter filter = new();
        PnlSummaryGroupBy[] axes = { PnlSummaryGroupBy.None, PnlSummaryGroupBy.Product };

        await using FinanceDbContext context = PostgresContextFactory.Finance(ConnectionString, TenantId);
        PnlReadStore store = new(context, new TestTenantContext(TenantId));

        IReadOnlyDictionary<PnlSummaryGroupBy, List<PnlSummaryGroup>> actual =
            await store.GetSummaryGroupsAsync(
                "RUB",
                filter,
                axes,
                PnlPeriodGranularity.Total,
                timeline,
                cancellationToken);
        IReadOnlyDictionary<PnlSummaryGroupBy, List<PnlSummaryGroup>> expected =
            await FoldFromStreamAsync(
                store,
                "RUB",
                filter,
                axes,
                PnlPeriodGranularity.Total,
                timeline,
                cancellationToken);

        foreach (PnlSummaryGroupBy axis in axes)
        {
            AssertAxisMatches(actual, expected, axis, PnlPeriodGranularity.Total, filter);
        }
    }

    [Fact]
    public async Task GetSummaryGroupsAsync_NoLines_ReturnsEmptyGroups()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        TaxProfileTimeline timeline = DefaultTimeline();

        await using FinanceDbContext context = PostgresContextFactory.Finance(ConnectionString, TenantId);
        PnlReadStore store = new(context, new TestTenantContext(TenantId));

        IReadOnlyDictionary<PnlSummaryGroupBy, List<PnlSummaryGroup>> groups =
            await store.GetSummaryGroupsAsync(
                "RUB",
                new PnlLineFilter(),
                new[] { PnlSummaryGroupBy.None },
                PnlPeriodGranularity.Total,
                timeline,
                cancellationToken);

        groups[PnlSummaryGroupBy.None].Should().BeEmpty();
    }

    private static void AssertAxisMatches(
        IReadOnlyDictionary<PnlSummaryGroupBy, List<PnlSummaryGroup>> actual,
        IReadOnlyDictionary<PnlSummaryGroupBy, List<PnlSummaryGroup>> expected,
        PnlSummaryGroupBy axis,
        PnlPeriodGranularity granularity,
        PnlLineFilter filter)
    {
        List<PnlSummaryRowView> actualRows = Project(actual, axis, granularity, filter);
        List<PnlSummaryRowView> expectedRows = Project(expected, axis, granularity, filter);

        actualRows.Should().BeEquivalentTo(
            expectedRows,
            options => options.WithStrictOrdering(),
            "axis {0} at {1} must match the line fold",
            axis,
            granularity);
    }

    private static List<PnlSummaryRowView> Project(
        IReadOnlyDictionary<PnlSummaryGroupBy, List<PnlSummaryGroup>> groups,
        PnlSummaryGroupBy axis,
        PnlPeriodGranularity granularity,
        PnlLineFilter filter)
    {
        IReadOnlyList<PnlSummaryGroup> axisGroups = groups.TryGetValue(axis, out List<PnlSummaryGroup>? list)
            ? list
            : Array.Empty<PnlSummaryGroup>();

        return PnlSummaryProjector.BuildRows(axisGroups, axis, granularity, filter.From, filter.To);
    }

    private static async Task<IReadOnlyDictionary<PnlSummaryGroupBy, List<PnlSummaryGroup>>> FoldFromStreamAsync(
        PnlReadStore store,
        string currency,
        PnlLineFilter filter,
        IReadOnlyList<PnlSummaryGroupBy> groupBys,
        PnlPeriodGranularity granularity,
        TaxProfileTimeline timeline,
        CancellationToken cancellationToken)
    {
        Dictionary<PnlSummaryGroupBy, Dictionary<(Guid? GroupId, DateOnly PeriodStart), PnlSummaryGroup>> folds =
            groupBys.ToDictionary(
                axis => axis,
                _ => new Dictionary<(Guid? GroupId, DateOnly PeriodStart), PnlSummaryGroup>());

        await foreach (PnlLineRow row in store.StreamForSummaryAsync(currency, filter, cancellationToken))
        {
            PnlLineView view = PnlViewFactory.BuildRow(row, timeline);

            if (!view.PeriodDate.HasValue)
            {
                continue;
            }

            DateOnly periodStart = PnlPeriodBuckets.StartOf(view.PeriodDate.Value, granularity);

            foreach (PnlSummaryGroupBy axis in groupBys)
            {
                (Guid? GroupId, DateOnly PeriodStart) key = (
                    axis switch
                    {
                        PnlSummaryGroupBy.Channel => view.ChannelId,
                        PnlSummaryGroupBy.None => null,
                        _ => view.ProductId,
                    },
                    periodStart);

                Dictionary<(Guid? GroupId, DateOnly PeriodStart), PnlSummaryGroup> groups = folds[axis];

                if (!groups.TryGetValue(key, out PnlSummaryGroup? group))
                {
                    group = new PnlSummaryGroup(key.GroupId, key.PeriodStart);
                    groups.Add(key, group);
                }

                group.Add(view, row.ControlDifferenceAmount);
            }
        }

        return folds.ToDictionary(axis => axis.Key, axis => axis.Value.Values.ToList());
    }

    private static TaxProfileTimeline DefaultTimeline()
    {
        return new TaxProfileTimeline(new List<TenantTaxProfileSnapshot>
        {
            new()
            {
                Regime = TaxRegime.UsnIncome,
                RatePercent = 6m,
                Vat = VatType.None,
                ValidFrom = new DateOnly(2026, 1, 1),
            },
        });
    }

    private async Task SeedAsync(CancellationToken cancellationToken)
    {
        await using FinanceDbContext context = PostgresContextFactory.Finance(ConnectionString, TenantId);

        Guid line1 = Guid.NewGuid();
        Guid line2 = Guid.NewGuid();
        Guid line3 = Guid.NewGuid();
        Guid line4 = Guid.NewGuid();
        Guid line5 = Guid.NewGuid();
        Guid line6 = Guid.NewGuid();
        Guid line7 = Guid.NewGuid();
        Guid line8 = Guid.NewGuid();
        Guid line9 = Guid.NewGuid();
        Guid line10 = Guid.NewGuid();

        context.PnlLines.AddRange(
            Line(line1, "RUB", saleDate: new DateOnly(2026, 1, 5), periodFrom: null, revenue: 1000m,
                netRevenue: 820m, cost: 300m, costComplete: true, completeness: PnlLineCompleteness.Complete,
                commission: -100m, acquiring: -10m, deliveryFee: -50m, penalty: -20m, quantity: 2),
            Line(line2, "RUB", saleDate: new DateOnly(2026, 1, 5), periodFrom: null, revenue: 1050m,
                netRevenue: 900m, cost: 200m, costComplete: true, completeness: PnlLineCompleteness.Provisional,
                quantity: 1, returnedQuantity: 1),
            Line(line3, "RUB", saleDate: new DateOnly(2026, 1, 6), periodFrom: null, revenue: 1050m,
                netRevenue: 800m, cost: 250m, costComplete: false, completeness: PnlLineCompleteness.Overdue,
                quantity: 3, controlDifference: 5.5m),
            Line(line4, "RUB", saleDate: null, periodFrom: new DateOnly(2026, 1, 7), revenue: null,
                netRevenue: -50m, cost: null, costComplete: null,
                completeness: PnlLineCompleteness.ClosedWithException, deliveryFee: -50m, quantity: 2,
                state: PnlLineState.NotCalculated),
            Line(line5, "RUB", saleDate: new DateOnly(2026, 2, 10), periodFrom: null, revenue: 1050m,
                netRevenue: 750m, cost: null, costComplete: null, completeness: PnlLineCompleteness.Complete),
            Line(line6, "RUB", saleDate: new DateOnly(2026, 2, 15), periodFrom: null, revenue: 1050m,
                netRevenue: 700m, cost: 200m, costComplete: true, completeness: PnlLineCompleteness.Complete,
                quantity: 2, returnedQuantity: 1),
            Line(line7, "USD", saleDate: new DateOnly(2026, 1, 5), periodFrom: null, revenue: 500m,
                netRevenue: 450m, cost: 100m, costComplete: true, completeness: PnlLineCompleteness.Complete),
            Line(line8, "RUB", saleDate: new DateOnly(2026, 3, 30), periodFrom: null, revenue: 1050m,
                netRevenue: 900m, cost: 100m, costComplete: true, completeness: PnlLineCompleteness.Provisional),
            Line(line9, "RUB", saleDate: null, periodFrom: null, revenue: 100m, netRevenue: 90m,
                cost: null, costComplete: null, completeness: PnlLineCompleteness.Complete,
                state: PnlLineState.NotCalculated),
            Line(line10, "RUB", saleDate: new DateOnly(2026, 3, 30), periodFrom: null, revenue: null,
                netRevenue: 300m, cost: null, costComplete: null, completeness: PnlLineCompleteness.Complete,
                quantity: 1, returnedQuantity: 1));

        context.OrderLineRefs.AddRange(
            Reference(line1, ChannelOne, ProductOne, ChannelProductOne, quantity: 2),
            Reference(line2, ChannelOne, ProductOne, channelProductId: null, quantity: 1),
            Reference(line3, ChannelTwo, ProductTwo, channelProductId: null, quantity: 3),
            Reference(line4, ChannelOne, ProductTwo, channelProductId: null, quantity: 2),
            Reference(line5, ChannelOne, productId: null, channelProductId: null, quantity: 1),
            Reference(line6, ChannelTwo, ProductOne, channelProductId: null, quantity: 2),
            Reference(line7, ChannelOne, ProductOne, channelProductId: null, quantity: 1),
            Reference(line8, ChannelOne, ProductTwo, channelProductId: null, quantity: 1),
            Reference(line9, ChannelOne, ProductOne, channelProductId: null, quantity: 1),
            Reference(line10, ChannelTwo, ProductTwo, channelProductId: null, quantity: 1));

        context.OrderLineCosts.AddRange(
            Cost(line1, ProductOne, new DateOnly(2026, 1, 5), isComplete: true),
            Cost(line2, ProductOne, new DateOnly(2026, 1, 5), isComplete: true),
            Cost(line3, ProductTwo, new DateOnly(2026, 1, 6), isComplete: false),
            Cost(line6, ProductOne, new DateOnly(2026, 2, 15), isComplete: true),
            Cost(line7, ProductOne, new DateOnly(2026, 1, 5), isComplete: true),
            Cost(line8, ProductTwo, new DateOnly(2026, 3, 30), isComplete: true));

        await context.SaveChangesAsync(cancellationToken);
    }

    private static PnlLine Line(
        Guid orderLineId,
        string currency,
        DateOnly? saleDate,
        DateOnly? periodFrom,
        decimal? revenue,
        decimal? netRevenue,
        decimal? cost,
        bool? costComplete,
        PnlLineCompleteness completeness,
        decimal? commission = null,
        decimal? acquiring = null,
        decimal? deliveryFee = null,
        decimal? refund = null,
        decimal? compensation = null,
        decimal? penalty = null,
        int quantity = 1,
        int returnedQuantity = 0,
        decimal? controlDifference = 0m,
        PnlLineState state = PnlLineState.Calculated)
    {
        return new PnlLine
        {
            Id = Guid.NewGuid(),
            OrderLineId = orderLineId,
            Currency = currency,
            SaleDate = saleDate,
            FinancialPeriodFrom = periodFrom,
            RevenueAmount = revenue,
            RevenueSource = ValueSource.ChannelFinanceReport,
            CommissionAmount = commission,
            AcquiringAmount = acquiring,
            DeliveryFeeAmount = deliveryFee,
            RefundAmount = refund,
            CompensationAmount = compensation,
            PenaltyAmount = penalty,
            NetRevenueAmount = netRevenue,
            NetRevenueSource = ValueSource.Derived,
            ProductionCostAmount = cost,
            ProductionCostIsComplete = costComplete,
            ControlDifferenceAmount = controlDifference,
            ReturnedQuantity = returnedQuantity,
            EntryCount = 1,
            State = state,
            CompletenessState = completeness,
            MissingDocumentTypes = new List<string>(),
            CreatedAt = Now,
        };
    }

    private static OrderLineRef Reference(
        Guid orderLineId,
        Guid channelId,
        Guid? productId,
        Guid? channelProductId,
        int quantity)
    {
        return new OrderLineRef
        {
            OrderLineId = orderLineId,
            OrderId = Guid.NewGuid(),
            ChannelId = channelId,
            ExternalOrderId = "order-" + orderLineId,
            ExternalLineId = "line-" + orderLineId,
            ExternalProductId = "sku-" + (productId?.ToString() ?? "unlinked"),
            ChannelProductId = channelProductId,
            ProductId = productId,
            Quantity = quantity,
            OrderDate = Now,
            Currency = "RUB",
            IsCancelled = false,
            UpdatedAt = Now,
        };
    }

    private static OrderLineCost Cost(Guid orderLineId, Guid productId, DateOnly asOfDate, bool isComplete)
    {
        return new OrderLineCost
        {
            OrderLineId = orderLineId,
            Status = OrderLineCostStatus.Resolved,
            ProductId = productId,
            AsOfDate = asOfDate,
            Quantity = 1,
            IsComplete = isComplete,
            WarningTypes = new List<string>(),
            ResolvedAt = Now,
            CreatedAt = Now,
        };
    }
}
