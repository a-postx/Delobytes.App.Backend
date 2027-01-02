using Delobytes.App.Backend.Contracts.Accounting;
using Delobytes.App.Backend.Finance.Application.Aggregation;
using Delobytes.App.Backend.Finance.Application.Expenses;
using Delobytes.App.Backend.Finance.Application.Interfaces;
using Delobytes.App.Backend.Finance.Application.Models;
using Delobytes.App.Backend.Finance.Application.ReadModels;
using Delobytes.App.Backend.Finance.Domain.Entities;
using Delobytes.App.Backend.Finance.Domain.Enums;
using MediatR;

namespace Delobytes.App.Backend.Finance.Application.Queries;

/// <summary>Metric of the overview strip.</summary>
public enum PnlOverviewKpiKey
{
    /// <summary>Gross revenue of the period.</summary>
    Revenue = 0,

    /// <summary>Revenue after every channel deduction.</summary>
    NetRevenue = 1,

    /// <summary>Units the period actually sold.</summary>
    Sold = 2,

    /// <summary>Revenue per sold unit.</summary>
    AverageCheck = 3,

    /// <summary>Share of the ordered units that was not returned, in percent.</summary>
    Buyout = 4,
}

/// <summary>Remark the overview raises about the period.</summary>
public enum PnlOverviewAttentionCode
{
    /// <summary>Expected documents past their window are still open.</summary>
    Overdue = 0,

    /// <summary>Sold lines without a known production cost: their margin is unknown.</summary>
    WithoutCost = 1,

    /// <summary>Revenue of lines whose catalogue product is not resolved.</summary>
    Unlinked = 2,

    /// <summary>Products whose known margin is negative.</summary>
    Loss = 3,

    /// <summary>Lines the reporting currency kept out of every figure.</summary>
    Currency = 4,
}

/// <summary>One metric with its movement against the comparison range.</summary>
public sealed class PnlOverviewKpiView
{
    public PnlOverviewKpiKey Key { get; set; }

    public decimal? Value { get; set; }

    public decimal? PreviousValue { get; set; }

    /// <summary>Gets or sets the relative change in percent; null when the comparison is meaningless.</summary>
    public decimal? DeltaPercent { get; set; }

    /// <summary>Gets or sets the absolute change in percentage points, for a metric that is already a share.</summary>
    public decimal? DeltaPoints { get; set; }
}

/// <summary>
/// Margin of the period with the figures a reader needs to judge it: the share of the revenue it
/// covers, the tax layer, and the movement against the comparison range.
/// </summary>
public sealed class PnlOverviewMarginView
{
    public decimal? Amount { get; set; }

    public decimal? PreviousAmount { get; set; }

    /// <summary>Gets or sets the change against the comparison range; null unless both sides are covered.</summary>
    public decimal? DeltaPercent { get; set; }

    public decimal? ContributionMarginPercent { get; set; }

    public decimal? ReturnOnSoldCostPercent { get; set; }

    /// <summary>Gets or sets the share of the revenue whose cost is known, in percent.</summary>
    public decimal? CoveragePercent { get; set; }

    public decimal? PreviousCoveragePercent { get; set; }

    /// <summary>Gets or sets a value indicating whether the margin covers every line of the period.</summary>
    public bool IsComplete { get; set; }

    /// <summary>Gets or sets a value indicating whether a tax profile exists for the period.</summary>
    public bool HasTaxProfile { get; set; }

    public decimal? EstimatedTaxAmount { get; set; }

    public decimal? TaxAdjustedMarginAmount { get; set; }

    /// <summary>Gets or sets a value indicating whether the tax layer covers every line of the period.</summary>
    public bool IsTaxAdjustedComplete { get; set; }
}

/// <summary>Kind of tax in the tenant's profile.</summary>
public enum PnlTaxKind
{
    /// <summary>USN «Доходы» charged on the revenue without VAT.</summary>
    UsnIncome = 0,

    /// <summary>VAT contained in the gross revenue.</summary>
    Vat = 1,
}

/// <summary>One tax line of the period: the rate, the base and the estimated amount.</summary>
public sealed class PnlOverviewTaxLineView
{
    public PnlTaxKind Kind { get; set; }

    public decimal RatePercent { get; set; }

    /// <summary>Gets or sets the base the tax is charged on.</summary>
    public decimal BaseAmount { get; set; }

    public decimal Amount { get; set; }
}

/// <summary>
/// Estimated taxes of the period split by kind and rate. The lines describe the same sale lines
/// the tax layer covers; a period that spans a profile change reports a line per rate pair.
/// </summary>
public sealed class PnlOverviewTaxesView
{
    public bool HasTaxProfile { get; set; }

    public bool IsComplete { get; set; }

    /// <summary>Gets or sets the share of the period revenue the profile covers, in percent.</summary>
    public decimal? CoveragePercent { get; set; }

    public List<PnlOverviewTaxLineView> Lines { get; set; } = new();

    public decimal? TotalTaxAmount { get; set; }
}

/// <summary>Profit left after the periodic expenses and every estimated tax of the period.</summary>
public sealed class PnlOverviewNetProfitView
{
    public decimal? Amount { get; set; }

    /// <summary>Gets or sets the net profit as a percentage of the period revenue.</summary>
    public decimal? MarginPercent { get; set; }

    public bool IsComplete { get; set; }
}

/// <summary>Channel of the period with its own figures and its share of the channel revenue.</summary>
public sealed class PnlOverviewChannelView
{
    public Guid? ChannelId { get; set; }

    public int Lines { get; set; }

    public decimal? RevenueAmount { get; set; }

    public decimal? NetRevenueAmount { get; set; }

    /// <summary>Gets or sets the money the channel withheld: revenue minus net revenue.</summary>
    public decimal? DeductionsAmount { get; set; }

    /// <summary>Gets or sets the withheld money as a percentage of the channel revenue.</summary>
    public decimal? DeductionsPercent { get; set; }

    public decimal? Margin { get; set; }

    public decimal? ContributionMarginPercent { get; set; }

    public bool IsMarginComplete { get; set; }

    /// <summary>Gets or sets the share of the revenue of the channels shown, in percent.</summary>
    public decimal SharePercent { get; set; }
}

/// <summary>A remark of the overview: what is wrong and how large the part of the period it holds is.</summary>
public sealed class PnlOverviewAttentionView
{
    public PnlOverviewAttentionCode Code { get; set; }

    /// <summary>Gets or sets the population the remark counts: lines, or products for a product remark.</summary>
    public int Count { get; set; }

    /// <summary>Gets or sets the money the remark describes, in the reporting currency.</summary>
    public decimal? Amount { get; set; }
}

/// <summary>One category of the periodic expense block of the overview.</summary>
public sealed class PnlOverviewExpenseCategoryView
{
    public Guid CategoryId { get; set; }

    public string Name { get; set; } = default!;

    public decimal Amount { get; set; }

    /// <summary>
    /// Gets or sets the amount of the category in the comparison range, zero when the category had
    /// no entries there, or null when no comparison range was requested. A previous-only category is
    /// reported with a zero current amount so the statement can show the whole movement.
    /// </summary>
    public decimal? PreviousAmount { get; set; }
}

/// <summary>
/// Periodic expenses of the period: storage, advertising, rent and other costs that belong to the
/// period rather than to an order line. They are reported apart from the line margin.
/// </summary>
public sealed class PnlOverviewPeriodExpensesView
{
    public decimal TotalAmount { get; set; }

    public decimal? PreviousTotalAmount { get; set; }

    public decimal? DeltaPercent { get; set; }

    public List<PnlOverviewExpenseCategoryView> Categories { get; set; } = new();

    /// <summary>Gets or sets Contribution Margin minus periodic expenses (OPEX).</summary>
    public decimal? OperatingProfitAmount { get; set; }

    /// <summary>Gets or sets the same operating profit for the comparison range.</summary>
    public decimal? PreviousOperatingProfitAmount { get; set; }

    /// <summary>
    /// Gets or sets the change of operating profit against the comparison range. Null when the
    /// margin populations are not comparable or there is no comparable base.
    /// </summary>
    public decimal? OperatingProfitDeltaPercent { get; set; }
}

public sealed class PnlOverviewResponse
{
    public DateOnly From { get; set; }

    public DateOnly To { get; set; }

    public DateOnly? ComparisonFrom { get; set; }

    public DateOnly? ComparisonTo { get; set; }

    public string Currency { get; set; } = default!;

    /// <summary>
    /// Gets or sets the whole period folded into one row. Null when the period holds no lines, so a
    /// client reads an empty period as "no figures", not as zeroes.
    /// </summary>
    public PnlSummaryRowView? Totals { get; set; }

    public PnlSummaryRowView? PreviousTotals { get; set; }

    public List<PnlOverviewKpiView> Kpis { get; set; } = new();

    public PnlOverviewMarginView Margin { get; set; } = new();

    public PnlOverviewTaxesView Taxes { get; set; } = new();

    /// <summary>
    /// Gets or sets the profit after the periodic expenses and every estimated tax. Null when the
    /// period expenses are not reported or no tax profile applies to the period.
    /// </summary>
    public PnlOverviewNetProfitView? NetProfit { get; set; }

    public List<PnlOverviewChannelView> Channels { get; set; } = new();

    public List<PnlOverviewAttentionView> Attention { get; set; } = new();

    /// <summary>
    /// Gets or sets the periodic expenses of the period and the operating profit derived from
    /// them. They are not attributed to SKUs and stay outside the line margin of the overview.
    /// Null when the request is scoped to products: operating expenses cannot be attributed to a
    /// product, so reporting them against the selected items would produce a misleading figure.
    /// </summary>
    public PnlOverviewPeriodExpensesView? PeriodExpenses { get; set; }

    /// <summary>
    /// Gets or sets the ordered management P&amp;L statement of the period with shares and the
    /// comparison, or null when the period holds no lines.
    /// </summary>
    public PnlStatementView? Statement { get; set; }

    /// <summary>
    /// Gets or sets the number of catalogue products the period holds. The rows themselves are not
    /// part of the overview: the page links to them instead of listing them.
    /// </summary>
    public int ProductCount { get; set; }

    public int ExcludedByCurrency { get; set; }

    public List<PnlCurrencyExclusion> ExcludedCurrencies { get; set; } = new();

    /// <summary>
    /// Gets or sets the data coverage of the period: the days its channels' financial reports do
    /// not cover yet. Figures of an incomplete period are the minimum known so far, so every
    /// comparison delta against another period is withheld.
    /// </summary>
    public PnlCoverageView Coverage { get; set; } = new();
}

/// <summary>
/// One request for the whole overview: the totals of the period, their movement against a
/// comparison range, the channels, and the remarks a reader should see before the figures.
/// </summary>
public sealed class GetPnlOverviewQuery : IRequest<PnlOverviewResponse>
{
    public PnlQueryFilter Filter { get; set; } = new();

    public DateOnly? ComparisonFrom { get; set; }

    public DateOnly? ComparisonTo { get; set; }
}

/// <summary>
/// Handles <see cref="GetPnlOverviewQuery"/>. The period is folded once along every dimension the
/// overview shows, so totals, channels and products cannot describe different snapshots of the
/// data; the comparison range is a second fold of its own.
/// </summary>
public sealed class GetPnlOverviewQueryHandler : IRequestHandler<GetPnlOverviewQuery, PnlOverviewResponse>
{
    // Below this share of the revenue a margin comparison pairs populations that differ too much
    // to be read as a change of the same figure.
    private const decimal MarginCoverageWarnPercent = 90m;

    private static readonly PnlSummaryGroupBy[] OverviewAxes =
    {
        PnlSummaryGroupBy.None,
        PnlSummaryGroupBy.Channel,
        PnlSummaryGroupBy.Product,
    };

    private readonly IPnlReadStore _store;
    private readonly IPnlExpenseStore _expenseStore;
    private readonly ITenantSettingsProvider _settingsProvider;
    private readonly TimeProvider _timeProvider;

    public GetPnlOverviewQueryHandler(
        IPnlReadStore store,
        IPnlExpenseStore expenseStore,
        ITenantSettingsProvider settingsProvider,
        TimeProvider timeProvider)
    {
        _store = store;
        _expenseStore = expenseStore;
        _settingsProvider = settingsProvider;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    public async Task<PnlOverviewResponse> Handle(
        GetPnlOverviewQuery request,
        CancellationToken cancellationToken)
    {
        TenantAccountingSettings settings =
            await _settingsProvider.GetAccountingSettingsAsync(cancellationToken);

        // The overview is the full picture of the period: its totals are the base the reader
        // reconciles with the source reports, so an omitted scope must not silently hide the
        // provisional part.
        PnlLineFilter filter = new()
        {
            ChannelId = request.Filter.ChannelId,
            ProductId = request.Filter.ProductId,
            ProductIds = request.Filter.ProductIds,
            ChannelProductId = request.Filter.ChannelProductId,
            From = request.Filter.From,
            To = request.Filter.To,
            CompletenessStates = PnlCompletenessFilter.Parse(
                request.Filter.Completeness ?? PnlCompletenessFilter.All),
        };

        // No response budget: the axes other than the totals are folded for their aggregates only,
        // so the number of rows never reaches the payload and the OOM ceiling stays the only limit.
        PnlSummaryAggregationSet current = await PnlSummaryAggregator.AggregateAsync(
            _store,
            _settingsProvider,
            settings.Currency,
            filter,
            OverviewAxes,
            PnlPeriodGranularity.Total,
            maxGroups: null,
            cancellationToken);

        PnlLineFilter? comparisonFilter = null;
        PnlSummaryAggregationSet? comparison = null;

        if (request.ComparisonFrom.HasValue && request.ComparisonTo.HasValue)
        {
            comparisonFilter = new PnlLineFilter
            {
                ChannelId = filter.ChannelId,
                ProductId = filter.ProductId,
                ProductIds = filter.ProductIds,
                ChannelProductId = filter.ChannelProductId,
                From = request.ComparisonFrom,
                To = request.ComparisonTo,
                CompletenessStates = filter.CompletenessStates,
            };

            comparison = await PnlSummaryAggregator.AggregateAsync(
                _store,
                _settingsProvider,
                settings.Currency,
                comparisonFilter,
                new[] { PnlSummaryGroupBy.None },
                PnlPeriodGranularity.Total,
                maxGroups: null,
                cancellationToken);
        }

        PnlOverviewPeriodExpensesView? periodExpenses = HasProductScope(request.Filter)
            ? null
            : await BuildPeriodExpensesAsync(
                _expenseStore,
                filter,
                settings.Currency,
                request.ComparisonFrom,
                request.ComparisonTo,
                cancellationToken);

        TaxProfileTimeline timeline = await PnlViewFactory.LoadTimelineAsync(
            _settingsProvider,
            cancellationToken);
        IReadOnlyList<PnlTaxBucket> taxBuckets = await _store.GetTaxBucketsAsync(
            settings.Currency,
            filter,
            timeline,
            PnlTaxBucketGrouping.TaxProfile,
            cancellationToken);
        IReadOnlyList<PnlTaxBucket> comparisonTaxBuckets =
            comparison != null && comparisonFilter != null
                ? await _store.GetTaxBucketsAsync(
                    settings.Currency,
                    comparisonFilter,
                    timeline,
                    PnlTaxBucketGrouping.TaxProfile,
                    cancellationToken)
                : Array.Empty<PnlTaxBucket>();

        TimeZoneInfo timeZone = TenantTimeZones.ResolveOrUtc(settings.TimeZoneId);
        DateOnly today = TenantTimeZones.DateAt(_timeProvider.GetUtcNow(), timeZone);
        IReadOnlyList<PnlChannelCoverage> channelCoverage = await _store.GetChannelCoverageAsync(
            filter.ChannelId,
            cancellationToken);
        PnlCoverageView coverage = PnlCoverageBuilder.Build(channelCoverage, filter.From, filter.To, today);
        bool comparisonComparable = true;

        if (comparisonFilter != null)
        {
            PnlCoverageView comparisonCoverage = PnlCoverageBuilder.Build(
                channelCoverage,
                comparisonFilter.From,
                comparisonFilter.To,
                today);
            comparisonComparable = comparisonCoverage.IsComplete;
        }

        return BuildResponse(
            settings,
            request,
            filter,
            comparisonFilter,
            current,
            comparison,
            periodExpenses,
            taxBuckets,
            comparisonTaxBuckets,
            coverage,
            comparisonComparable);
    }

    internal static PnlOverviewResponse BuildResponse(
        TenantAccountingSettings settings,
        GetPnlOverviewQuery request,
        PnlLineFilter filter,
        PnlLineFilter? comparisonFilter,
        PnlSummaryAggregationSet current,
        PnlSummaryAggregationSet? comparison,
        PnlOverviewPeriodExpensesView? periodExpenses,
        IReadOnlyList<PnlTaxBucket> taxBuckets,
        IReadOnlyList<PnlTaxBucket> comparisonTaxBuckets,
        PnlCoverageView? coverage = null,
        bool comparisonComparable = true)
    {
        PnlSummaryRowView? totals = Project(current, PnlSummaryGroupBy.None, filter).FirstOrDefault();
        PnlSummaryRowView? previous = comparison != null && comparisonFilter != null
            ? Project(comparison, PnlSummaryGroupBy.None, comparisonFilter).FirstOrDefault()
            : null;
        List<PnlSummaryRowView> channels = Project(current, PnlSummaryGroupBy.Channel, filter);
        List<PnlSummaryRowView> products = Project(current, PnlSummaryGroupBy.Product, filter);

        // An incomplete period understates its figures, so a delta against another period would be
        // read as a real change of the business: the comparison is withheld until the data arrives.
        bool periodCoverageComplete = coverage?.IsComplete ?? true;
        bool deltasComparable = periodCoverageComplete && comparisonComparable;

        PnlOverviewMarginView margin = BuildMargin(totals, previous, out bool marginComparable, deltasComparable);

        if (periodExpenses != null)
        {
            if (!deltasComparable)
            {
                periodExpenses.DeltaPercent = null;
            }

            ApplyOperatingProfit(periodExpenses, margin, previous, marginComparable);
        }

        PnlOverviewTaxesView taxes = BuildTaxes(totals, taxBuckets);
        PnlOverviewTaxesView previousTaxes = BuildTaxes(previous, comparisonTaxBuckets);
        PnlOverviewNetProfitView? netProfit = BuildNetProfit(totals, margin, periodExpenses, taxes);
        PnlStatementView? statement = PnlStatementBuilder.Build(
            totals,
            previous,
            taxes,
            previousTaxes,
            periodExpenses,
            netProfit,
            deltasComparable);

        return new PnlOverviewResponse
        {
            From = filter.From ?? totals?.PeriodStart ?? default,
            To = filter.To ?? totals?.PeriodEnd ?? default,
            ComparisonFrom = request.ComparisonFrom,
            ComparisonTo = request.ComparisonTo,
            Currency = settings.Currency,
            Totals = totals,
            PreviousTotals = previous,
            Kpis = BuildKpis(totals, previous, deltasComparable),
            Margin = margin,
            Taxes = taxes,
            NetProfit = netProfit,
            Channels = BuildChannels(channels),
            Attention = BuildAttention(totals, products, current.ExcludedCurrencies),
            PeriodExpenses = periodExpenses,
            Statement = statement,
            ProductCount = products.Count(row => row.ProductId.HasValue),
            ExcludedByCurrency = current.ExcludedCurrencies.Sum(exclusion => exclusion.Lines),
            ExcludedCurrencies = current.ExcludedCurrencies,
            Coverage = coverage ?? new PnlCoverageView(),
        };
    }

    internal static bool HasProductScope(PnlQueryFilter filter)
    {
        return filter.ProductId.HasValue
            || filter.ProductIds is { Length: > 0 }
            || filter.ChannelProductId.HasValue;
    }

    internal static async Task<PnlOverviewPeriodExpensesView> BuildPeriodExpensesAsync(
        IPnlExpenseStore expenseStore,
        PnlLineFilter filter,
        string currency,
        DateOnly? comparisonFrom,
        DateOnly? comparisonTo,
        CancellationToken cancellationToken)
    {
        if (!filter.From.HasValue || !filter.To.HasValue)
        {
            return new PnlOverviewPeriodExpensesView();
        }

        bool hasComparison = comparisonFrom.HasValue && comparisonTo.HasValue;

        IReadOnlyList<PnlExpenseCategoryAmount> currentAmounts = await expenseStore.SumCurrentByCategoryAsync(
            filter.From.Value,
            filter.To.Value,
            filter.ChannelId,
            categoryId: null,
            currency,
            cancellationToken);

        IReadOnlyList<PnlExpenseCategoryAmount> previousAmounts = hasComparison
            ? await expenseStore.SumCurrentByCategoryAsync(
                comparisonFrom!.Value,
                comparisonTo!.Value,
                filter.ChannelId,
                categoryId: null,
                currency,
                cancellationToken)
            : Array.Empty<PnlExpenseCategoryAmount>();

        if (currentAmounts.Count == 0 && previousAmounts.Count == 0)
        {
            return new PnlOverviewPeriodExpensesView
            {
                PreviousTotalAmount = hasComparison ? 0m : null,
            };
        }

        IReadOnlyList<PnlExpenseCategory> categories = await expenseStore.GetCategoriesAsync(
            ensureSystemDefaults: false,
            cancellationToken);

        Dictionary<Guid, PnlExpenseCategory> categoriesById = categories.ToDictionary(category => category.Id);
        PnlExpensePeriodTotal total = PnlExpenseCalculator.BuildTotal(
            ToAmountDictionary(currentAmounts),
            categoriesById);
        PnlExpensePeriodTotal? previousTotal = hasComparison
            ? PnlExpenseCalculator.BuildTotal(ToAmountDictionary(previousAmounts), categoriesById)
            : null;

        Dictionary<Guid, decimal> currentByCategory = total.Categories.ToDictionary(
            item => item.CategoryId,
            item => item.Amount);
        Dictionary<Guid, decimal> previousByCategory = previousTotal?.Categories.ToDictionary(
            item => item.CategoryId,
            item => item.Amount) ?? new Dictionary<Guid, decimal>();

        List<PnlOverviewExpenseCategoryView> categoryViews = total.Categories
            .Select(item => new PnlOverviewExpenseCategoryView
            {
                CategoryId = item.CategoryId,
                Name = item.Name,
                Amount = item.Amount,
                PreviousAmount = hasComparison
                    ? previousByCategory.GetValueOrDefault(item.CategoryId)
                    : null,
            })
            .ToList();

        if (previousTotal != null)
        {
            // A category that only existed in the comparison range still belongs to the statement:
            // its current amount is zero, so the movement of the whole expense block adds up.
            foreach (PnlExpenseCategoryTotal previousCategory in previousTotal.Categories)
            {
                if (currentByCategory.ContainsKey(previousCategory.CategoryId))
                {
                    continue;
                }

                categoryViews.Add(new PnlOverviewExpenseCategoryView
                {
                    CategoryId = previousCategory.CategoryId,
                    Name = previousCategory.Name,
                    Amount = 0m,
                    PreviousAmount = previousCategory.Amount,
                });
            }
        }

        return new PnlOverviewPeriodExpensesView
        {
            TotalAmount = total.Amount,
            PreviousTotalAmount = previousTotal?.Amount,
            DeltaPercent = PercentDelta(total.Amount, previousTotal?.Amount),
            Categories = categoryViews,
        };
    }

    private static void ApplyOperatingProfit(
        PnlOverviewPeriodExpensesView periodExpenses,
        PnlOverviewMarginView margin,
        PnlSummaryRowView? previous,
        bool marginComparable)
    {
        if (margin.Amount is not decimal contributionMargin)
        {
            return;
        }

        periodExpenses.OperatingProfitAmount = Math.Round(
            contributionMargin - periodExpenses.TotalAmount,
            2,
            MidpointRounding.AwayFromZero);

        if (previous?.Margin is not decimal previousMargin
            || periodExpenses.PreviousTotalAmount is not decimal previousExpenses)
        {
            return;
        }

        periodExpenses.PreviousOperatingProfitAmount = Math.Round(
            previousMargin - previousExpenses,
            2,
            MidpointRounding.AwayFromZero);

        if (marginComparable)
        {
            periodExpenses.OperatingProfitDeltaPercent = PercentDelta(
                periodExpenses.OperatingProfitAmount,
                periodExpenses.PreviousOperatingProfitAmount);
        }
    }

    private static Dictionary<Guid, decimal> ToAmountDictionary(IReadOnlyList<PnlExpenseCategoryAmount> amounts)
    {
        Dictionary<Guid, decimal> result = new();

        foreach (PnlExpenseCategoryAmount amount in amounts)
        {
            result[amount.CategoryId] = amount.Amount;
        }

        return result;
    }

    private static List<PnlSummaryRowView> Project(
        PnlSummaryAggregationSet set,
        PnlSummaryGroupBy groupBy,
        PnlLineFilter filter)
    {
        return PnlSummaryProjector.BuildRows(
            set.Groups.TryGetValue(groupBy, out List<PnlSummaryGroup>? groups)
                ? groups
                : new List<PnlSummaryGroup>(),
            groupBy,
            PnlPeriodGranularity.Total,
            filter.From,
            filter.To);
    }

    private static List<PnlOverviewKpiView> BuildKpis(
        PnlSummaryRowView? totals,
        PnlSummaryRowView? previous,
        bool deltasComparable)
    {
        decimal? averageCheck = AverageCheck(totals);
        decimal? buyout = BuyoutPercent(totals);

        return new List<PnlOverviewKpiView>
        {
            new()
            {
                Key = PnlOverviewKpiKey.Revenue,
                Value = totals?.RevenueAmount,
                PreviousValue = previous?.RevenueAmount,
                DeltaPercent = deltasComparable
                    ? PercentDelta(totals?.RevenueAmount, previous?.RevenueAmount)
                    : null,
            },
            new()
            {
                Key = PnlOverviewKpiKey.NetRevenue,
                Value = totals?.NetRevenueAmount,
                PreviousValue = previous?.NetRevenueAmount,
                DeltaPercent = deltasComparable
                    ? PercentDelta(totals?.NetRevenueAmount, previous?.NetRevenueAmount)
                    : null,
            },
            new()
            {
                Key = PnlOverviewKpiKey.Sold,
                Value = totals?.QuantitySold,
                PreviousValue = previous?.QuantitySold,
                DeltaPercent = deltasComparable
                    ? PercentDelta(totals?.QuantitySold, previous?.QuantitySold)
                    : null,
            },
            new()
            {
                Key = PnlOverviewKpiKey.AverageCheck,
                Value = averageCheck,
                PreviousValue = AverageCheck(previous),
                DeltaPercent = deltasComparable
                    ? PercentDelta(averageCheck, AverageCheck(previous))
                    : null,
            },
            new()
            {
                Key = PnlOverviewKpiKey.Buyout,
                Value = buyout,
                PreviousValue = BuyoutPercent(previous),
                DeltaPoints = deltasComparable
                    ? PointDelta(buyout, BuyoutPercent(previous))
                    : null,
            },
        };
    }

    private static PnlOverviewMarginView BuildMargin(
        PnlSummaryRowView? totals,
        PnlSummaryRowView? previous,
        out bool comparable,
        bool deltasComparable)
    {
        decimal? coverage = CoveragePercent(totals);
        decimal? previousCoverage = CoveragePercent(previous);

        // A delta of a partially covered margin compares different populations, so it is reported
        // only when both sides are covered enough for the change to mean a change of the same figure.
        comparable = deltasComparable
            && coverage >= MarginCoverageWarnPercent
            && previousCoverage >= MarginCoverageWarnPercent;

        return new PnlOverviewMarginView
        {
            Amount = totals?.Margin,
            PreviousAmount = previous?.Margin,
            DeltaPercent = comparable
                ? PercentDelta(totals?.Margin, previous?.Margin)
                : null,
            ContributionMarginPercent = totals?.ContributionMarginPercent,
            ReturnOnSoldCostPercent = totals?.ReturnOnSoldCostPercent,
            CoveragePercent = coverage,
            PreviousCoveragePercent = previousCoverage,
            IsComplete = totals?.IsMarginComplete ?? false,
            HasTaxProfile = totals?.EstimatedTax.HasValue == true,
            EstimatedTaxAmount = totals?.EstimatedTax,
            TaxAdjustedMarginAmount = totals?.TaxAdjustedMargin,
            IsTaxAdjustedComplete = totals?.IsTaxAdjustedMarginComplete ?? false,
        };
    }

    internal static PnlOverviewTaxesView BuildTaxes(
        PnlSummaryRowView? totals,
        IReadOnlyList<PnlTaxBucket> buckets)
    {
        List<PnlOverviewTaxLineView> lines = new();

        foreach (IGrouping<(decimal UsnRate, decimal VatRate), PnlTaxBucket> group in buckets
            .GroupBy(bucket => (UsnRate: bucket.UsnRatePercent, VatRate: bucket.VatRatePercent))
            .OrderBy(group => group.Key.UsnRate)
            .ThenBy(group => group.Key.VatRate))
        {
            decimal revenue = group.Sum(bucket => bucket.RevenueAmount);
            decimal rawVat = group.Sum(bucket => bucket.VatAmount);
            decimal rawUsn = group.Sum(bucket => bucket.UsnAmount);

            lines.Add(new PnlOverviewTaxLineView
            {
                Kind = PnlTaxKind.UsnIncome,
                RatePercent = group.Key.UsnRate,
                BaseAmount = Math.Round(revenue - rawVat, 2, MidpointRounding.AwayFromZero),
                Amount = Math.Round(rawUsn, 2, MidpointRounding.AwayFromZero),
            });

            if (group.Key.VatRate > 0m)
            {
                lines.Add(new PnlOverviewTaxLineView
                {
                    Kind = PnlTaxKind.Vat,
                    RatePercent = group.Key.VatRate,
                    BaseAmount = Math.Round(revenue, 2, MidpointRounding.AwayFromZero),
                    Amount = Math.Round(rawVat, 2, MidpointRounding.AwayFromZero),
                });
            }
        }

        List<PnlOverviewTaxLineView> ordered = lines
            .OrderBy(line => line.Kind)
            .ThenByDescending(line => line.RatePercent)
            .ToList();

        // A period without a taxable sale still reports the profile, but there is no revenue share
        // to measure the coverage against: the widget then shows the profile without tax lines.
        bool hasTaxProfile = ordered.Count > 0 || totals?.EstimatedTax.HasValue == true;
        decimal taxedRevenue = buckets.Sum(bucket => bucket.RevenueAmount);
        decimal? coverage = totals is { RevenueAmount: > 0m } && buckets.Count > 0
            ? Math.Round(taxedRevenue / totals.RevenueAmount.Value * 100m, 1)
            : null;
        bool isComplete = totals is { RevenueAmount: > 0m }
            && taxedRevenue >= totals.RevenueAmount.Value - 0.01m;
        decimal? totalTax = ordered.Count > 0
            ? Math.Round(ordered.Sum(line => line.Amount), 2, MidpointRounding.AwayFromZero)
            : hasTaxProfile ? 0m : null;

        return new PnlOverviewTaxesView
        {
            HasTaxProfile = hasTaxProfile,
            IsComplete = isComplete,
            CoveragePercent = coverage,
            Lines = ordered,
            TotalTaxAmount = totalTax,
        };
    }

    internal static PnlOverviewNetProfitView? BuildNetProfit(
        PnlSummaryRowView? totals,
        PnlOverviewMarginView margin,
        PnlOverviewPeriodExpensesView? periodExpenses,
        PnlOverviewTaxesView taxes)
    {
        if (periodExpenses?.OperatingProfitAmount is not decimal operatingProfit
            || !taxes.HasTaxProfile
            || taxes.TotalTaxAmount is not decimal totalTax)
        {
            return null;
        }

        decimal amount = Math.Round(operatingProfit - totalTax, 2, MidpointRounding.AwayFromZero);
        decimal? marginPercent = totals is { RevenueAmount: > 0m }
            ? Math.Round(amount / totals.RevenueAmount.Value * 100m, 1)
            : null;

        return new PnlOverviewNetProfitView
        {
            Amount = amount,
            MarginPercent = marginPercent,
            IsComplete = margin.IsComplete && taxes.IsComplete,
        };
    }

    private static List<PnlOverviewChannelView> BuildChannels(List<PnlSummaryRowView> rows)
    {
        // A line without a channel is reported by the unlinked remark, not as a channel of its own.
        List<PnlSummaryRowView> withChannel = rows
            .Where(row => row.ChannelId.HasValue)
            .OrderByDescending(row => row.RevenueAmount ?? 0m)
            .ToList();

        decimal totalRevenue = withChannel.Sum(row => row.RevenueAmount ?? 0m);

        return withChannel
            .Select(row => new PnlOverviewChannelView
            {
                ChannelId = row.ChannelId,
                Lines = row.Lines,
                RevenueAmount = row.RevenueAmount,
                NetRevenueAmount = row.NetRevenueAmount,
                DeductionsAmount = row.RevenueAmount.HasValue && row.NetRevenueAmount.HasValue
                    ? row.RevenueAmount.Value - row.NetRevenueAmount.Value
                    : null,
                DeductionsPercent = row is { RevenueAmount: > 0m } && row.NetRevenueAmount.HasValue
                    ? Math.Round(
                        (row.RevenueAmount.Value - row.NetRevenueAmount.Value) / row.RevenueAmount.Value * 100m,
                        1)
                    : null,
                Margin = row.Margin,
                ContributionMarginPercent = row.ContributionMarginPercent,
                IsMarginComplete = row.IsMarginComplete,
                SharePercent = totalRevenue > 0m
                    ? Math.Round((row.RevenueAmount ?? 0m) / totalRevenue * 100m, 1)
                    : 0m,
            })
            .ToList();
    }

    private static List<PnlOverviewAttentionView> BuildAttention(
        PnlSummaryRowView? totals,
        List<PnlSummaryRowView> products,
        List<PnlCurrencyExclusion> excludedCurrencies)
    {
        List<PnlOverviewAttentionView> items = new();

        if (totals is { OverdueLines: > 0 })
        {
            items.Add(new PnlOverviewAttentionView
            {
                Code = PnlOverviewAttentionCode.Overdue,
                Count = totals.OverdueLines,
                Amount = totals.OverdueRevenueAmount,
            });
        }

        List<PnlSummaryRowView> withoutCost = products
            .Where(row => row.ProductId.HasValue && row.NetRevenueWithoutCostAmount > 0m)
            .ToList();

        if (withoutCost.Count > 0)
        {
            items.Add(new PnlOverviewAttentionView
            {
                Code = PnlOverviewAttentionCode.WithoutCost,
                Count = withoutCost.Count,
                Amount = withoutCost.Sum(row => row.NetRevenueWithoutCostAmount),
            });
        }

        List<PnlSummaryRowView> unlinked = products
            .Where(row => row.IsUnlinkedProduct && (row.RevenueAmount ?? 0m) > 0m)
            .ToList();

        if (unlinked.Count > 0)
        {
            items.Add(new PnlOverviewAttentionView
            {
                Code = PnlOverviewAttentionCode.Unlinked,
                Count = unlinked.Sum(row => row.Lines),
                Amount = unlinked.Sum(row => row.RevenueAmount ?? 0m),
            });
        }

        List<PnlSummaryRowView> loss = products
            .Where(row => row.Margin.HasValue && row.Margin.Value < 0m)
            .ToList();

        if (loss.Count > 0)
        {
            items.Add(new PnlOverviewAttentionView
            {
                Code = PnlOverviewAttentionCode.Loss,
                Count = loss.Count,
                Amount = loss.Sum(row => row.Margin ?? 0m),
            });
        }

        int excludedLines = excludedCurrencies.Sum(exclusion => exclusion.Lines);

        if (excludedLines > 0)
        {
            items.Add(new PnlOverviewAttentionView
            {
                Code = PnlOverviewAttentionCode.Currency,
                Count = excludedLines,
            });
        }

        return items;
    }

    private static decimal? AverageCheck(PnlSummaryRowView? row)
    {
        return row is { QuantitySold: > 0 } && row.RevenueAmount.HasValue
            ? row.RevenueAmount.Value / row.QuantitySold
            : null;
    }

    private static decimal? BuyoutPercent(PnlSummaryRowView? row)
    {
        return row is { QuantityOrdered: > 0 }
            ? (decimal)row.QuantitySold / row.QuantityOrdered * 100m
            : null;
    }

    private static decimal? CoveragePercent(PnlSummaryRowView? row)
    {
        return row is { RevenueAmount: > 0m }
            ? Math.Round(row.RevenueWithMarginAmount / row.RevenueAmount!.Value * 100m, 1)
            : null;
    }

    // A base of zero has no percentage change: the movement is unknown, not infinite.
    private static decimal? PercentDelta(decimal? current, decimal? previous)
    {
        if (!current.HasValue || !previous.HasValue || previous.Value == 0m)
        {
            return null;
        }

        return Math.Round((current.Value - previous.Value) / Math.Abs(previous.Value) * 100m, 1);
    }

    private static decimal? PointDelta(decimal? current, decimal? previous)
    {
        return current.HasValue && previous.HasValue
            ? Math.Round(current.Value - previous.Value, 1)
            : null;
    }
}
