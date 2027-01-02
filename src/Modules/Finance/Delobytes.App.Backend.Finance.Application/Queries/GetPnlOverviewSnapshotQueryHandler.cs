using Delobytes.App.Backend.Catalog.Contracts.Lookup;
using Delobytes.App.Backend.Contracts.Accounting;
using Delobytes.App.Backend.Finance.Application.Aggregation;
using Delobytes.App.Backend.Finance.Application.Interfaces;
using Delobytes.App.Backend.Finance.Application.Labeling;
using Delobytes.App.Backend.Finance.Application.Models;
using Delobytes.App.Backend.Finance.Application.Ranking;
using Delobytes.App.Backend.Finance.Application.ReadModels;
using MediatR;

namespace Delobytes.App.Backend.Finance.Application.Queries;

/// <summary>
/// One snapshot of the overview page: the overview with its comparison, the dynamics series and
/// the two product rankings, all read from one repeatable-read transaction and one period scan.
/// </summary>
public sealed class PnlOverviewSnapshotResponse
{
    public PnlOverviewResponse Overview { get; set; } = new();

    public PnlSummaryResponse Series { get; set; } = new();

    public PnlProductRankingResponse RankingTop { get; set; } = new();

    public PnlProductRankingResponse RankingBottom { get; set; } = new();
}

/// <summary>
/// Request of the whole overview page. The series step and both rankings share the same period and
/// filter with the overview, so the page no longer asks for them separately.
/// </summary>
public sealed class GetPnlOverviewSnapshotQuery : IRequest<PnlOverviewSnapshotResponse>
{
    public PnlQueryFilter Filter { get; set; } = new();

    public DateOnly? ComparisonFrom { get; set; }

    public DateOnly? ComparisonTo { get; set; }

    public PnlPeriodGranularity Granularity { get; set; } = PnlPeriodGranularity.Day;

    public int RankingTake { get; set; } = 5;

    public PnlRankingCoverage RankingCoverage { get; set; } = PnlRankingCoverage.Complete;
}

/// <summary>
/// Handles the overview snapshot. The period is loaded once for the overview axes and once for the
/// series buckets; adjustments and currency exclusions are loaded once each and folded into both
/// sets. Both rankings are built from the product groups of the overview fold, so the page reads
/// the period three times at most (current, series, comparison) instead of five times, and every
/// block shares the same transaction snapshot.
/// </summary>
public sealed class GetPnlOverviewSnapshotQueryHandler
    : IRequestHandler<GetPnlOverviewSnapshotQuery, PnlOverviewSnapshotResponse>
{
    private static readonly PnlSummaryGroupBy[] OverviewAxes =
    {
        PnlSummaryGroupBy.None,
        PnlSummaryGroupBy.Channel,
        PnlSummaryGroupBy.Product,
    };

    private static readonly PnlSummaryGroupBy[] SeriesAxes = { PnlSummaryGroupBy.None };

    private readonly IPnlReadStore _store;
    private readonly IPnlExpenseStore _expenseStore;
    private readonly IPnlReadSnapshot _readSnapshot;
    private readonly ITenantSettingsProvider _settingsProvider;
    private readonly IProductSkuLookup _skuLookup;
    private readonly TimeProvider _timeProvider;

    public GetPnlOverviewSnapshotQueryHandler(
        IPnlReadStore store,
        IPnlExpenseStore expenseStore,
        IPnlReadSnapshot readSnapshot,
        ITenantSettingsProvider settingsProvider,
        IProductSkuLookup skuLookup,
        TimeProvider timeProvider)
    {
        _store = store;
        _expenseStore = expenseStore;
        _readSnapshot = readSnapshot;
        _settingsProvider = settingsProvider;
        _skuLookup = skuLookup;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    public async Task<PnlOverviewSnapshotResponse> Handle(
        GetPnlOverviewSnapshotQuery request,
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

        PnlLineFilter? comparisonFilter = null;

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
        }

        TaxProfileTimeline timeline = await PnlViewFactory.LoadTimelineAsync(
            _settingsProvider,
            cancellationToken);

        await using IAsyncDisposable snapshot = await _readSnapshot.BeginAsync(cancellationToken);

        IReadOnlyList<PnlProductAdjustment> adjustments = await _store.GetProductAdjustmentsAsync(
            filter,
            cancellationToken);
        IReadOnlyList<PnlCurrencyExclusion> exclusions = await _store.GetCurrencyExclusionsAsync(
            settings.Currency,
            filter,
            cancellationToken);
        IReadOnlyList<PnlTaxBucket> taxBuckets = await _store.GetTaxBucketsAsync(
            settings.Currency,
            filter,
            timeline,
            PnlTaxBucketGrouping.TaxProfile,
            cancellationToken);

        IReadOnlyDictionary<PnlSummaryGroupBy, List<PnlSummaryGroup>> currentGroups =
            await _store.GetSummaryGroupsAsync(
                settings.Currency,
                filter,
                OverviewAxes,
                PnlPeriodGranularity.Total,
                timeline,
                cancellationToken);
        PnlSummaryAggregationSet current = PnlSummaryAggregator.BuildSet(
            currentGroups,
            adjustments,
            exclusions,
            settings.Currency,
            filter,
            OverviewAxes,
            PnlPeriodGranularity.Total,
            maxGroups: null);

        IReadOnlyDictionary<PnlSummaryGroupBy, List<PnlSummaryGroup>> seriesGroups =
            await _store.GetSummaryGroupsAsync(
                settings.Currency,
                filter,
                SeriesAxes,
                request.Granularity,
                timeline,
                cancellationToken);
        PnlSummaryAggregationSet seriesSet = PnlSummaryAggregator.BuildSet(
            seriesGroups,
            adjustments,
            exclusions,
            settings.Currency,
            filter,
            SeriesAxes,
            request.Granularity,
            maxGroups: null);

        PnlSummaryAggregationSet? comparisonSet = null;

        if (comparisonFilter != null)
        {
            IReadOnlyList<PnlProductAdjustment> comparisonAdjustments =
                await _store.GetProductAdjustmentsAsync(comparisonFilter, cancellationToken);
            IReadOnlyDictionary<PnlSummaryGroupBy, List<PnlSummaryGroup>> comparisonGroups =
                await _store.GetSummaryGroupsAsync(
                    settings.Currency,
                    comparisonFilter,
                    SeriesAxes,
                    PnlPeriodGranularity.Total,
                    timeline,
                    cancellationToken);

            comparisonSet = PnlSummaryAggregator.BuildSet(
                comparisonGroups,
                comparisonAdjustments,
                lineExclusions: null,
                settings.Currency,
                comparisonFilter,
                SeriesAxes,
                PnlPeriodGranularity.Total,
                maxGroups: null);
        }

        IReadOnlyList<PnlTaxBucket> comparisonTaxBuckets =
            comparisonSet != null && comparisonFilter != null
                ? await _store.GetTaxBucketsAsync(
                    settings.Currency,
                    comparisonFilter,
                    timeline,
                    PnlTaxBucketGrouping.TaxProfile,
                    cancellationToken)
                : Array.Empty<PnlTaxBucket>();

        PnlOverviewPeriodExpensesView? periodExpenses = GetPnlOverviewQueryHandler.HasProductScope(request.Filter)
            ? null
            : await GetPnlOverviewQueryHandler.BuildPeriodExpensesAsync(
                _expenseStore,
                filter,
                settings.Currency,
                request.ComparisonFrom,
                request.ComparisonTo,
                cancellationToken);

        GetPnlOverviewQuery overviewQuery = new()
        {
            Filter = request.Filter,
            ComparisonFrom = request.ComparisonFrom,
            ComparisonTo = request.ComparisonTo,
        };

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

        PnlOverviewResponse overview = GetPnlOverviewQueryHandler.BuildResponse(
            settings,
            overviewQuery,
            filter,
            comparisonFilter,
            current,
            comparisonSet,
            periodExpenses,
            taxBuckets,
            comparisonTaxBuckets,
            coverage,
            comparisonComparable);

        List<PnlSummaryRowView> seriesRows = PnlSummaryProjector.BuildRows(
            seriesSet.Groups.TryGetValue(PnlSummaryGroupBy.None, out List<PnlSummaryGroup>? seriesGroupList)
                ? seriesGroupList
                : new List<PnlSummaryGroup>(),
            PnlSummaryGroupBy.None,
            request.Granularity,
            filter.From,
            filter.To);

        int excludedByCurrency = current.ExcludedCurrencies.Sum(exclusion => exclusion.Lines);

        PnlSummaryResponse series = new()
        {
            Rows = seriesRows,
            Currency = settings.Currency,
            GroupBy = PnlSummaryGroupBy.None,
            ExcludedByCurrency = excludedByCurrency,
            ExcludedCurrencies = current.ExcludedCurrencies,
        };

        List<PnlSummaryGroup> productGroups = current.Groups.TryGetValue(PnlSummaryGroupBy.Product, out List<PnlSummaryGroup>? groups)
            ? groups
            : new List<PnlSummaryGroup>();
        List<PnlSummaryRowView> productRows = PnlSummaryProjector.BuildRows(
            productGroups,
            PnlSummaryGroupBy.Product,
            PnlPeriodGranularity.Total,
            filter.From,
            filter.To);

        PnlProductRankingResponse rankingTop = await BuildRankingAsync(
            productRows,
            descending: true,
            request,
            settings.Currency,
            current.ExcludedCurrencies,
            excludedByCurrency,
            cancellationToken);
        PnlProductRankingResponse rankingBottom = await BuildRankingAsync(
            productRows,
            descending: false,
            request,
            settings.Currency,
            current.ExcludedCurrencies,
            excludedByCurrency,
            cancellationToken);

        return new PnlOverviewSnapshotResponse
        {
            Overview = overview,
            Series = series,
            RankingTop = rankingTop,
            RankingBottom = rankingBottom,
        };
    }

    private async Task<PnlProductRankingResponse> BuildRankingAsync(
        List<PnlSummaryRowView> rows,
        bool descending,
        GetPnlOverviewSnapshotQuery request,
        string currency,
        List<PnlCurrencyExclusion> exclusions,
        int excludedByCurrency,
        CancellationToken cancellationToken)
    {
        PnlRankingResult ranking = PnlProductRanking.Rank(
            rows,
            PnlRankingSortKey.Margin,
            descending,
            request.RankingTake,
            request.RankingCoverage,
            minRevenue: null);

        await PnlSkuLabeler.ApplyAsync(_skuLookup, ranking.Rows, cancellationToken);

        return new PnlProductRankingResponse
        {
            Rows = ranking.Rows,
            RankedRows = ranking.RankedRows,
            TotalRows = ranking.TotalRows,
            Currency = currency,
            ExcludedByCurrency = excludedByCurrency,
            ExcludedCurrencies = exclusions,
            SortBy = PnlRankingSortKey.Margin,
            Descending = descending,
            Take = request.RankingTake,
            Coverage = request.RankingCoverage,
            MinRevenue = null,
        };
    }
}
