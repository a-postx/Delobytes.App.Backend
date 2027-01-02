using System.Runtime.CompilerServices;
using Delobytes.App.Backend.Contracts.Accounting;
using Delobytes.App.Backend.Finance.Application.Aggregation;
using Delobytes.App.Backend.Finance.Application.Interfaces;
using Delobytes.App.Backend.Finance.Application.Models;
using Delobytes.App.Backend.Finance.Application.Queries;
using Delobytes.App.Backend.Finance.Application.ReadModels;

namespace Delobytes.App.Backend.Tests.Application.Finance.Fakes;

/// <summary>
/// Read-store double for the P&amp;L handlers. Three tests used to carry their own copy: one returned
/// a page, one threw for the page and filtered the summary stream, one ignored the filter. The shared
/// fake returns the page and never filters unless the test asks for it, so the doubles cannot silently
/// disagree about what a filter means.
/// </summary>
internal sealed class PnlReadStoreFake : IPnlReadStore
{
    private readonly PnlLinePage _page;
    private readonly IReadOnlyList<PnlLineRow> _rows;

    public PnlReadStoreFake(PnlLinePage page, IReadOnlyList<PnlLineRow>? rows = null)
    {
        _page = page;
        _rows = rows ?? page.Rows;
    }

    public PnlReadStoreFake(IReadOnlyList<PnlLineRow> rows)
        : this(new PnlLinePage(), rows)
    {
    }

    /// <summary>
    /// Gets or sets a value indicating whether the summary stream applies the period itself. The
    /// store does it in production, so a test that reads a range must opt in; the default keeps the
    /// double transparent for handlers that already filter.
    /// </summary>
    public bool AppliesPeriodFilter { get; init; }

    public PnlLineFilter? LastFilter { get; private set; }

    /// <summary>Gets the ordering the handler asked for.</summary>
    public PnlLineSort? LastSort { get; private set; }

    /// <summary>Gets the cursor the handler parsed out of the continuation token.</summary>
    public PnlLineCursor? LastCursor { get; private set; }

    public PnlLineFilter? LastCurrencyFilter { get; private set; }

    /// <summary>Gets or sets the exclusions the summary handler reads next to the totals.</summary>
    public IReadOnlyList<PnlCurrencyExclusion> CurrencyExclusions { get; set; } =
        Array.Empty<PnlCurrencyExclusion>();

    /// <summary>Gets or sets the product adjustments the summary handler folds into its groups.</summary>
    public IReadOnlyList<PnlProductAdjustment> ProductAdjustments { get; set; } =
        Array.Empty<PnlProductAdjustment>();

    /// <summary>Gets the filter the handler used to read product adjustments.</summary>
    public PnlLineFilter? LastProductAdjustmentFilter { get; private set; }

    /// <summary>Gets the filter the handler used to read tax buckets.</summary>
    public PnlLineFilter? LastTaxFilter { get; private set; }

    /// <summary>Gets the number of times tax buckets were requested.</summary>
    public int TaxReads { get; private set; }

    /// <summary>Gets the number of times the aggregated summary was requested.</summary>
    public int SummaryReads { get; private set; }

    /// <summary>Gets the number of times product adjustments were requested.</summary>
    public int AdjustmentReads { get; private set; }

    /// <summary>Gets the number of times currency exclusions were requested.</summary>
    public int ExclusionReads { get; private set; }

    /// <summary>Gets the number of rows the fake folded into summary groups.</summary>
    public int SummarizedRows { get; private set; }

    public Task<PnlLinePage> GetLinesAsync(
        string currency,
        PnlLineFilter filter,
        PnlLineSort sort,
        int take,
        PnlLineCursor? after,
        CancellationToken cancellationToken)
    {
        LastFilter = filter;
        LastSort = sort;
        LastCursor = after;

        return Task.FromResult(_page);
    }

    public Task<IReadOnlyList<PnlCurrencyExclusion>> GetCurrencyExclusionsAsync(
        string currency,
        PnlLineFilter filter,
        CancellationToken cancellationToken)
    {
        LastCurrencyFilter = filter;
        ExclusionReads++;

        return Task.FromResult(CurrencyExclusions);
    }

    public async IAsyncEnumerable<PnlLineRow> StreamForSummaryAsync(
        string currency,
        PnlLineFilter filter,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        LastFilter = filter;

        foreach (PnlLineRow row in SelectRows(filter))
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return row;
        }

        await Task.CompletedTask;
    }

    public Task<IReadOnlyDictionary<PnlSummaryGroupBy, List<PnlSummaryGroup>>> GetSummaryGroupsAsync(
        string currency,
        PnlLineFilter filter,
        IReadOnlyList<PnlSummaryGroupBy> groupBys,
        PnlPeriodGranularity granularity,
        TaxProfileTimeline timeline,
        CancellationToken cancellationToken)
    {
        LastFilter = filter;
        SummaryReads++;

        List<PnlSummaryGroupBy> axes = groupBys.Distinct().ToList();
        Dictionary<PnlSummaryGroupBy, Dictionary<(Guid? GroupId, DateOnly PeriodStart), PnlSummaryGroup>> folds =
            axes.ToDictionary(
                axis => axis,
                _ => new Dictionary<(Guid? GroupId, DateOnly PeriodStart), PnlSummaryGroup>());

        foreach (PnlLineRow row in SelectRows(filter))
        {
            cancellationToken.ThrowIfCancellationRequested();
            SummarizedRows++;

            PnlLineView view = PnlViewFactory.BuildRow(row, timeline);

            if (!view.PeriodDate.HasValue)
            {
                continue;
            }

            DateOnly periodStart = PnlPeriodBuckets.StartOf(view.PeriodDate.Value, granularity);

            foreach (PnlSummaryGroupBy axis in axes)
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

        return Task.FromResult<IReadOnlyDictionary<PnlSummaryGroupBy, List<PnlSummaryGroup>>>(
            folds.ToDictionary(axis => axis.Key, axis => axis.Value.Values.ToList()));
    }

    /// <summary>Gets or sets the last covered day per channel.</summary>
    public IReadOnlyList<PnlChannelCoverage> ChannelCoverage { get; set; } =
        Array.Empty<PnlChannelCoverage>();

    public Task<IReadOnlyList<PnlChannelCoverage>> GetChannelCoverageAsync(
        Guid? channelId,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<PnlChannelCoverage> coverage = channelId.HasValue
            ? ChannelCoverage.Where(channel => channel.ChannelId == channelId.Value).ToList()
            : ChannelCoverage;

        return Task.FromResult(coverage);
    }

    public Task<IReadOnlyList<PnlTaxBucket>> GetTaxBucketsAsync(
        string? currency,
        PnlLineFilter filter,
        TaxProfileTimeline timeline,
        PnlTaxBucketGrouping grouping,
        CancellationToken cancellationToken)
    {
        LastTaxFilter = filter;
        TaxReads++;

        bool groupDaily = grouping == PnlTaxBucketGrouping.DailyChannelCurrency;
        Dictionary<(DateOnly? PeriodDate, Guid? ChannelId, string? Currency, decimal UsnRate, decimal VatRate), PnlTaxBucket>
            buckets = new();

        foreach (PnlLineRow row in SelectRows(filter))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!row.SaleDate.HasValue || !row.RevenueAmount.HasValue)
            {
                continue;
            }

            TenantTaxProfileSnapshot? profile = timeline.Resolve(row.SaleDate.Value);

            if (profile == null)
            {
                continue;
            }

            decimal vatRate = PnlTaxCalculator.VatRate(profile.Vat);
            decimal vatAmount = PnlTaxCalculator.EstimatedVat(row.RevenueAmount.Value, profile.Vat) ?? 0m;
            decimal usnAmount = PnlTaxCalculator.EstimatedTax(row.RevenueAmount.Value, profile) ?? 0m;
            (DateOnly? PeriodDate, Guid? ChannelId, string? Currency, decimal UsnRate, decimal VatRate) key = groupDaily
                ? (row.SaleDate, row.ChannelId, row.Currency, profile.RatePercent, vatRate)
                : (null, null, null, profile.RatePercent, vatRate);

            if (!buckets.TryGetValue(key, out PnlTaxBucket? bucket))
            {
                bucket = new PnlTaxBucket
                {
                    PeriodDate = key.PeriodDate,
                    ChannelId = key.ChannelId,
                    Currency = key.Currency,
                    UsnRatePercent = profile.RatePercent,
                    VatRatePercent = vatRate,
                };
                buckets.Add(key, bucket);
            }

            bucket.Lines++;
            bucket.RevenueAmount += row.RevenueAmount.Value;
            bucket.VatAmount += vatAmount;
            bucket.UsnAmount += usnAmount;
        }

        return Task.FromResult<IReadOnlyList<PnlTaxBucket>>(
            buckets.Values.Where(bucket => bucket.Lines > 0).ToList());
    }

    public Task<IReadOnlyList<PnlProductAdjustment>> GetProductAdjustmentsAsync(
        PnlLineFilter filter,
        CancellationToken cancellationToken)
    {
        LastProductAdjustmentFilter = filter;
        AdjustmentReads++;

        return Task.FromResult(ProductAdjustments);
    }

    public Task<PnlDiagnosticsResult> GetDiagnosticsAsync(
        string currency,
        Guid? channelId,
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken)
    {
        return Task.FromResult(new PnlDiagnosticsResult());
    }

    private IEnumerable<PnlLineRow> SelectRows(PnlLineFilter filter)
    {
        IEnumerable<PnlLineRow> selected = _rows;

        if (AppliesPeriodFilter)
        {
            if (filter.From.HasValue)
            {
                selected = SelectByPeriod(selected, row =>
                    row.PeriodDate.HasValue && row.PeriodDate.Value >= filter.From.Value);
            }

            if (filter.To.HasValue)
            {
                selected = SelectByPeriod(selected, row =>
                    row.PeriodDate.HasValue && row.PeriodDate.Value <= filter.To.Value);
            }
        }

        return selected;
    }

    private static IEnumerable<PnlLineRow> SelectByPeriod(
        IEnumerable<PnlLineRow> rows,
        Func<PnlLineRow, bool> predicate)
    {
        foreach (PnlLineRow row in rows)
        {
            if (predicate(row))
            {
                yield return row;
            }
        }
    }
}
