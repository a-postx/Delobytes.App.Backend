using Delobytes.App.Backend.Contracts.Accounting;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Finance.Application.Aggregation;
using Delobytes.App.Backend.Finance.Application.Interfaces;
using Delobytes.App.Backend.Finance.Application.ReadModels;
using MediatR;

namespace Delobytes.App.Backend.Finance.Application.Queries;

/// <summary>Bucket size of the margin dynamics series of the dashboard.</summary>
public enum MarginHorizon
{
    /// <summary>Twelve monthly buckets ending with the month of the period end.</summary>
    Month = 0,

    /// <summary>Twelve weekly buckets ending with the week of the period end.</summary>
    Week = 1,

    /// <summary>Thirty daily buckets ending with the period end.</summary>
    Day = 2,
}

/// <summary>Margin of the period with its comparison, coverage, tax layer and revenue structure.</summary>
public sealed class PnlMarginDashboardMarginView
{
    public decimal? Amount { get; set; }

    public decimal? PreviousAmount { get; set; }

    /// <summary>Gets or sets the relative change; null unless both periods are covered enough to compare.</summary>
    public decimal? DeltaPercent { get; set; }

    /// <summary>Gets or sets the absolute change of the margin; null together with <see cref="DeltaPercent"/>.</summary>
    public decimal? DeltaAmount { get; set; }

    public decimal? ContributionMarginPercent { get; set; }

    /// <summary>Gets or sets the share of the revenue whose cost is known, in percent.</summary>
    public decimal? CoveragePercent { get; set; }

    public bool IsComplete { get; set; }

    /// <summary>Gets or sets a value indicating whether the period runs through the current day.</summary>
    public bool IsPartial { get; set; }

    public PnlMarginDashboardTaxView Tax { get; set; } = new();

    public PnlMarginDashboardStructureView Structure { get; set; } = new();
}

/// <summary>Tax layer of the period: an estimate by the tax profile, not a tax return.</summary>
public sealed class PnlMarginDashboardTaxView
{
    public bool HasTaxProfile { get; set; }

    public decimal? EstimatedTaxAmount { get; set; }

    public decimal? TaxAdjustedMarginAmount { get; set; }

    public bool IsComplete { get; set; }
}

/// <summary>Revenue split into the parts the coverage card shows; the parts add up to the revenue.</summary>
public sealed class PnlMarginDashboardStructureView
{
    public decimal RevenueAmount { get; set; }

    public decimal DeductionsAmount { get; set; }

    public decimal DeductionsPercent { get; set; }

    public decimal WithoutCostAmount { get; set; }

    public decimal WithoutCostPercent { get; set; }

    public decimal CostAmount { get; set; }

    public decimal CostPercent { get; set; }

    public decimal MarginAmount { get; set; }

    public decimal MarginPercent { get; set; }
}

/// <summary>Channel of the period with its margin, coverage and share of the total margin.</summary>
public sealed class PnlMarginDashboardChannelView
{
    public Guid ChannelId { get; set; }

    public decimal? Margin { get; set; }

    public decimal? ContributionMarginPercent { get; set; }

    public decimal? CoveragePercent { get; set; }

    public bool IsComplete { get; set; }

    /// <summary>Gets or sets the share of the total margin of the period, in percent.</summary>
    public decimal SharePercent { get; set; }
}

/// <summary>Margin of one channel in one bucket of the dynamics series.</summary>
public sealed class PnlMarginDashboardChannelPointView
{
    public Guid ChannelId { get; set; }

    public decimal? Margin { get; set; }
}

/// <summary>One bucket of the dynamics series with the margin of every channel.</summary>
public sealed class PnlMarginDashboardPointView
{
    public DateOnly PeriodStart { get; set; }

    public DateOnly PeriodEnd { get; set; }

    /// <summary>Gets or sets a value indicating whether the bucket is cut by the range or still in progress.</summary>
    public bool IsPartial { get; set; }

    public decimal? Margin { get; set; }

    public decimal? ContributionMarginPercent { get; set; }

    public decimal? CoveragePercent { get; set; }

    public bool IsComplete { get; set; }

    public List<PnlMarginDashboardChannelPointView> Channels { get; set; } = new();
}

/// <summary>Dynamics series of the dashboard for the requested horizon.</summary>
public sealed class PnlMarginDashboardSeriesView
{
    public MarginHorizon Horizon { get; set; }

    public DateOnly From { get; set; }

    public DateOnly To { get; set; }

    public List<PnlMarginDashboardPointView> Points { get; set; } = new();
}

/// <summary>Response of the margin dashboard query.</summary>
public sealed class PnlMarginDashboardResponse
{
    public string Currency { get; set; } = default!;

    /// <summary>Gets or sets a value indicating whether the period holds at least one line.</summary>
    public bool HasData { get; set; }

    public DateOnly From { get; set; }

    public DateOnly To { get; set; }

    public DateOnly? ComparisonFrom { get; set; }

    public DateOnly? ComparisonTo { get; set; }

    public PnlMarginDashboardMarginView Margin { get; set; } = new();

    public List<PnlMarginDashboardChannelView> Channels { get; set; } = new();

    public PnlMarginDashboardSeriesView Series { get; set; } = new();
}

/// <summary>
/// One request for the whole margin dashboard: the margin of the period with its comparison and
/// revenue structure, the channels with their coverage and margin share, and the dynamics series
/// split by channel.
/// </summary>
public sealed class GetMarginDashboardQuery : IRequest<PnlMarginDashboardResponse>
{
    public PnlQueryFilter Filter { get; set; } = new();

    public DateOnly? ComparisonFrom { get; set; }

    public DateOnly? ComparisonTo { get; set; }

    public MarginHorizon Horizon { get; set; } = MarginHorizon.Month;

    /// <summary>Gets or sets the tenant's current date: a bucket that contains it is not finished yet.</summary>
    public DateOnly? AsOf { get; set; }
}

/// <summary>
/// Handles <see cref="GetMarginDashboardQuery"/>. The period is folded once along the totals and
/// channel axes, the comparison range is a fold of its own, and the dynamics series is folded at
/// the requested horizon; everything the dashboard prints is computed here so the page only
/// formats the figures.
/// </summary>
public sealed class GetMarginDashboardQueryHandler : IRequestHandler<GetMarginDashboardQuery, PnlMarginDashboardResponse>
{
    // Below this share of the revenue a margin comparison pairs populations that differ too much
    // to be read as a change of the same figure.
    private const decimal MarginCoverageWarnPercent = 90m;
    private const int MonthPeriods = 12;
    private const int WeekPeriods = 12;
    private const int DayPeriods = 30;

    private readonly IPnlReadStore _store;
    private readonly ITenantSettingsProvider _settingsProvider;

    public GetMarginDashboardQueryHandler(
        IPnlReadStore store,
        ITenantSettingsProvider settingsProvider)
    {
        _store = store;
        _settingsProvider = settingsProvider;
    }

    /// <inheritdoc/>
    public async Task<PnlMarginDashboardResponse> Handle(
        GetMarginDashboardQuery request,
        CancellationToken cancellationToken)
    {
        TenantAccountingSettings settings =
            await _settingsProvider.GetAccountingSettingsAsync(cancellationToken);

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

        PnlSummaryAggregationSet current = await PnlSummaryAggregator.AggregateAsync(
            _store,
            _settingsProvider,
            settings.Currency,
            filter,
            new[] { PnlSummaryGroupBy.None, PnlSummaryGroupBy.Channel },
            PnlPeriodGranularity.Total,
            maxGroups: null,
            cancellationToken);

        PnlSummaryRowView? totals = Project(current, PnlSummaryGroupBy.None, filter).FirstOrDefault();
        List<PnlSummaryRowView> channelRows = Project(current, PnlSummaryGroupBy.Channel, filter);

        PnlSummaryRowView? previous = null;

        if (request.ComparisonFrom.HasValue && request.ComparisonTo.HasValue)
        {
            PnlLineFilter comparisonFilter = new()
            {
                ChannelId = filter.ChannelId,
                ProductId = filter.ProductId,
                ProductIds = filter.ProductIds,
                ChannelProductId = filter.ChannelProductId,
                From = request.ComparisonFrom,
                To = request.ComparisonTo,
                CompletenessStates = filter.CompletenessStates,
            };

            PnlSummaryAggregationSet comparison = await PnlSummaryAggregator.AggregateAsync(
                _store,
                _settingsProvider,
                settings.Currency,
                comparisonFilter,
                new[] { PnlSummaryGroupBy.None },
                PnlPeriodGranularity.Total,
                maxGroups: null,
                cancellationToken);

            previous = Project(comparison, PnlSummaryGroupBy.None, comparisonFilter).FirstOrDefault();
        }

        PnlMarginDashboardSeriesView series = await BuildSeriesAsync(
            request,
            filter,
            settings.Currency,
            channelRows,
            cancellationToken);

        return new PnlMarginDashboardResponse
        {
            Currency = settings.Currency,
            HasData = totals is not null,
            From = filter.From ?? totals?.PeriodStart ?? default,
            To = filter.To ?? totals?.PeriodEnd ?? default,
            ComparisonFrom = request.ComparisonFrom,
            ComparisonTo = request.ComparisonTo,
            Margin = BuildMargin(totals, previous, request.AsOf),
            Channels = BuildChannels(channelRows, totals),
            Series = series,
        };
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

    private async Task<PnlMarginDashboardSeriesView> BuildSeriesAsync(
        GetMarginDashboardQuery request,
        PnlLineFilter periodFilter,
        string currency,
        List<PnlSummaryRowView> periodChannels,
        CancellationToken cancellationToken)
    {
        DateOnly anchor = periodFilter.To ?? periodFilter.From ?? default;
        (DateOnly seriesFrom, PnlPeriodGranularity granularity) = SeriesWindow(anchor, request.Horizon);

        PnlLineFilter seriesFilter = new()
        {
            ChannelId = periodFilter.ChannelId,
            ProductId = periodFilter.ProductId,
            ProductIds = periodFilter.ProductIds,
            ChannelProductId = periodFilter.ChannelProductId,
            From = seriesFrom,
            To = anchor,
            CompletenessStates = periodFilter.CompletenessStates,
        };

        PnlSummaryAggregationSet seriesSet = await PnlSummaryAggregator.AggregateAsync(
            _store,
            _settingsProvider,
            currency,
            seriesFilter,
            new[] { PnlSummaryGroupBy.None, PnlSummaryGroupBy.Channel },
            granularity,
            maxGroups: null,
            cancellationToken);

        List<PnlSummaryRowView> totalRows = PnlSummaryProjector.BuildRows(
            seriesSet.Groups.TryGetValue(PnlSummaryGroupBy.None, out List<PnlSummaryGroup>? totalGroups)
                ? totalGroups
                : new List<PnlSummaryGroup>(),
            PnlSummaryGroupBy.None,
            granularity,
            seriesFrom,
            anchor);

        List<PnlSummaryRowView> channelRows = PnlSummaryProjector.BuildRows(
            seriesSet.Groups.TryGetValue(PnlSummaryGroupBy.Channel, out List<PnlSummaryGroup>? channelGroups)
                ? channelGroups
                : new List<PnlSummaryGroup>(),
            PnlSummaryGroupBy.Channel,
            granularity,
            seriesFrom,
            anchor);

        Dictionary<(Guid ChannelId, DateOnly PeriodStart), decimal?> channelMargins = new();

        foreach (PnlSummaryRowView row in channelRows)
        {
            if (row.ChannelId.HasValue)
            {
                channelMargins[(row.ChannelId.Value, row.PeriodStart)] = row.Margin;
            }
        }

        List<Guid> channelIds = periodChannels
            .Where(row => row.ChannelId.HasValue)
            .Select(row => row.ChannelId!.Value)
            .Union(channelRows.Where(row => row.ChannelId.HasValue).Select(row => row.ChannelId!.Value))
            .Distinct()
            .ToList();

        List<PnlMarginDashboardPointView> points = totalRows
            .OrderBy(row => row.PeriodStart)
            .Select(row => new PnlMarginDashboardPointView
            {
                PeriodStart = row.PeriodStart,
                PeriodEnd = row.PeriodEnd,
                IsPartial = row.IsPartial || IsUnfinished(row.PeriodStart, row.PeriodEnd, request.AsOf),
                Margin = row.Margin,
                ContributionMarginPercent = row.ContributionMarginPercent,
                CoveragePercent = CoveragePercent(row),
                IsComplete = row.IsMarginComplete,
                Channels = channelIds
                    .Select(channelId => new PnlMarginDashboardChannelPointView
                    {
                        ChannelId = channelId,
                        Margin = channelMargins.TryGetValue((channelId, row.PeriodStart), out decimal? margin)
                            ? margin
                            : null,
                    })
                    .ToList(),
            })
            .ToList();

        return new PnlMarginDashboardSeriesView
        {
            Horizon = request.Horizon,
            From = seriesFrom,
            To = anchor,
            Points = points,
        };
    }

    private static PnlMarginDashboardMarginView BuildMargin(
        PnlSummaryRowView? totals,
        PnlSummaryRowView? previous,
        DateOnly? asOf)
    {
        decimal? coverage = CoveragePercent(totals);
        decimal? previousCoverage = CoveragePercent(previous);

        // A delta of a partially covered margin compares different populations, so it is reported
        // only when both sides are covered enough for the change to mean a change of the same figure.
        bool comparable = coverage >= MarginCoverageWarnPercent
            && previousCoverage >= MarginCoverageWarnPercent;
        decimal? deltaPercent = comparable
            ? PercentDelta(totals?.Margin, previous?.Margin)
            : null;

        return new PnlMarginDashboardMarginView
        {
            Amount = totals?.Margin,
            PreviousAmount = previous?.Margin,
            DeltaPercent = deltaPercent,
            DeltaAmount = deltaPercent.HasValue && totals?.Margin.HasValue == true && previous?.Margin.HasValue == true
                ? totals.Margin.Value - previous.Margin.Value
                : null,
            ContributionMarginPercent = totals?.ContributionMarginPercent,
            CoveragePercent = coverage,
            IsComplete = totals?.IsMarginComplete ?? false,
            IsPartial = asOf.HasValue && totals is not null && totals.PeriodEnd >= asOf.Value,
            Tax = new PnlMarginDashboardTaxView
            {
                HasTaxProfile = totals?.EstimatedTax.HasValue == true,
                EstimatedTaxAmount = totals?.EstimatedTax,
                TaxAdjustedMarginAmount = totals?.TaxAdjustedMargin,
                IsComplete = totals?.IsTaxAdjustedMarginComplete ?? false,
            },
            Structure = BuildStructure(totals),
        };
    }

    private static PnlMarginDashboardStructureView BuildStructure(PnlSummaryRowView? totals)
    {
        if (totals is null)
        {
            return new PnlMarginDashboardStructureView();
        }

        decimal revenue = totals.RevenueAmount ?? 0m;
        decimal deductions = revenue - (totals.NetRevenueAmount ?? 0m);
        decimal withoutCost = totals.NetRevenueWithoutCostAmount;
        decimal cost = totals.ProductionCostWithMarginAmount;
        decimal margin = totals.Margin ?? 0m;

        return new PnlMarginDashboardStructureView
        {
            RevenueAmount = revenue,
            DeductionsAmount = deductions,
            DeductionsPercent = PercentOf(Math.Max(0m, deductions), revenue),
            WithoutCostAmount = withoutCost,
            WithoutCostPercent = PercentOf(Math.Max(0m, withoutCost), revenue),
            CostAmount = cost,
            CostPercent = PercentOf(Math.Max(0m, cost), revenue),
            MarginAmount = margin,
            MarginPercent = PercentOf(Math.Max(0m, margin), revenue),
        };
    }

    private static List<PnlMarginDashboardChannelView> BuildChannels(
        List<PnlSummaryRowView> rows,
        PnlSummaryRowView? totals)
    {
        decimal totalMargin = totals?.Margin ?? 0m;

        return rows
            .Where(row => row.ChannelId.HasValue)
            .OrderByDescending(row => row.Margin ?? 0m)
            .ThenBy(row => row.ChannelId)
            .Select(row => new PnlMarginDashboardChannelView
            {
                ChannelId = row.ChannelId!.Value,
                Margin = row.Margin,
                ContributionMarginPercent = row.ContributionMarginPercent,
                CoveragePercent = CoveragePercent(row),
                IsComplete = row.IsMarginComplete,
                SharePercent = MarginShare(row.Margin, totalMargin),
            })
            .ToList();
    }

    private static (DateOnly From, PnlPeriodGranularity Granularity) SeriesWindow(
        DateOnly anchor,
        MarginHorizon horizon)
    {
        return horizon switch
        {
            MarginHorizon.Week => (
                PnlPeriodBuckets.StartOf(anchor, PnlPeriodGranularity.Week).AddDays(-7 * (WeekPeriods - 1)),
                PnlPeriodGranularity.Week),
            MarginHorizon.Day => (anchor.AddDays(-(DayPeriods - 1)), PnlPeriodGranularity.Day),
            _ => (
                new DateOnly(anchor.Year, anchor.Month, 1).AddMonths(-(MonthPeriods - 1)),
                PnlPeriodGranularity.Month),
        };
    }

    private static bool IsUnfinished(DateOnly periodStart, DateOnly periodEnd, DateOnly? asOf)
    {
        return asOf.HasValue && periodStart <= asOf.Value && periodEnd >= asOf.Value;
    }

    private static decimal? CoveragePercent(PnlSummaryRowView? row)
    {
        return row is { RevenueAmount: > 0m }
            ? Math.Round(row.RevenueWithMarginAmount / row.RevenueAmount!.Value * 100m, 1)
            : null;
    }

    private static decimal MarginShare(decimal? margin, decimal totalMargin)
    {
        if (!margin.HasValue || totalMargin == 0m)
        {
            return 0m;
        }

        return Math.Round(margin.Value / totalMargin * 100m, 1);
    }

    private static decimal PercentOf(decimal value, decimal total)
    {
        return total > 0m ? Math.Round(value / total * 100m, 1) : 0m;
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
}
