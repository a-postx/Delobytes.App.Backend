using System.Globalization;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using System.Text;
using Delobytes.App.Backend.Contracts.Accounting;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Finance.Application.Aggregation;
using Delobytes.App.Backend.Finance.Application.Attribution;
using Delobytes.App.Backend.Finance.Application.Interfaces;
using Delobytes.App.Backend.Finance.Application.Models;
using Delobytes.App.Backend.Finance.Application.Queries;
using Delobytes.App.Backend.Finance.Application.ReadModels;
using Delobytes.App.Backend.Finance.Domain.Entities;
using Delobytes.App.Backend.Finance.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Delobytes.App.Backend.Finance.Infrastructure.Persistence.Stores;

/// <summary>
/// EF Core implementation of <see cref="IPnlReadStore"/>.
/// </summary>
public class PnlReadStore : IPnlReadStore
{
    private static readonly Expression<Func<OrderLineRef, AttributionCandidate>> ToCandidate =
        reference => new AttributionCandidate(
            reference.OrderLineId,
            reference.ChannelId,
            reference.ExternalOrderId,
            reference.ExternalLineId,
            reference.ExternalProductId);

    private readonly FinanceDbContext _context;
    private readonly ITenantContext _tenantContext;

    public PnlReadStore(FinanceDbContext context, ITenantContext tenantContext)
    {
        _context = context;
        _tenantContext = tenantContext;
    }

    /// <inheritdoc/>
    public async Task<PnlLinePage> GetLinesAsync(
        string currency,
        PnlLineFilter filter,
        PnlLineSort sort,
        int take,
        PnlLineCursor? after,
        CancellationToken cancellationToken)
    {
        EnsureTenant();

        if (take < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(take), take, "A page must contain at least one row.");
        }

        // One row past the page tells us whether another page exists without a second round trip.
        List<PnlLineRow> rows = await BuildPageQuery(currency, filter, sort, after)
            .Take(take + 1)
            .ToListAsync(cancellationToken);

        bool hasMore = rows.Count > take;

        if (hasMore)
        {
            rows.RemoveRange(take, rows.Count - take);
        }

        return new PnlLinePage
        {
            Rows = rows,
            NextToken = hasMore ? PnlLineCursor.ForRow(rows[rows.Count - 1], sort).ToString() : null,
            ExcludedByCurrency = await BuildFilteredQuery(filter)
                .CountAsync(row => row.Currency != currency, cancellationToken),
        };
    }

    /// <inheritdoc/>
    public async IAsyncEnumerable<PnlLineRow> StreamForSummaryAsync(
        string currency,
        PnlLineFilter filter,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // Checked before the first row is pulled: a missing tenant must fail the call, not surface
        // halfway through the caller's loop.
        EnsureTenant();

        await foreach (PnlLineRow row in BuildLinesQuery(currency, filter)
            .AsAsyncEnumerable()
            .WithCancellation(cancellationToken))
        {
            yield return row;
        }
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyDictionary<PnlSummaryGroupBy, List<PnlSummaryGroup>>> GetSummaryGroupsAsync(
        string currency,
        PnlLineFilter filter,
        IReadOnlyList<PnlSummaryGroupBy> groupBys,
        PnlPeriodGranularity granularity,
        TaxProfileTimeline timeline,
        CancellationToken cancellationToken)
    {
        EnsureTenant();
        ArgumentNullException.ThrowIfNull(timeline);

        List<PnlSummaryGroupBy> axes = groupBys.Distinct().ToList();
        Dictionary<PnlSummaryGroupBy, List<PnlSummaryGroup>> groups = axes
            .ToDictionary(axis => axis, _ => new List<PnlSummaryGroup>());

        if (axes.Count == 0)
        {
            return groups;
        }

        (string sql, object[] parameters) = BuildSummaryGroupsSql(
            _tenantContext.TenantId!.Value,
            currency,
            filter,
            axes,
            granularity,
            timeline);

        List<PnlSummaryGroupAggregate> aggregates = await _context.Database
            .SqlQueryRaw<PnlSummaryGroupAggregate>(sql, parameters)
            .ToListAsync(cancellationToken);

        Dictionary<PnlSummaryGroupBy, Dictionary<(Guid? GroupId, DateOnly PeriodStart), PnlSummaryGroupAggregate>> merged =
            axes.ToDictionary(
                axis => axis,
                _ => new Dictionary<(Guid? GroupId, DateOnly PeriodStart), PnlSummaryGroupAggregate>());

        foreach (PnlSummaryGroupAggregate aggregate in aggregates)
        {
            foreach (PnlSummaryGroupBy axis in axes)
            {
                Guid? groupId = axis switch
                {
                    PnlSummaryGroupBy.Channel => aggregate.ChannelId,
                    PnlSummaryGroupBy.Product => aggregate.ProductId,
                    _ => null,
                };

                (Guid? GroupId, DateOnly PeriodStart) key = (groupId, aggregate.PeriodStart);
                Dictionary<(Guid? GroupId, DateOnly PeriodStart), PnlSummaryGroupAggregate> axisGroups = merged[axis];

                if (!axisGroups.TryGetValue(key, out PnlSummaryGroupAggregate? target))
                {
                    target = new PnlSummaryGroupAggregate { PeriodStart = aggregate.PeriodStart };
                    axisGroups.Add(key, target);
                }

                target.Add(aggregate);
            }
        }

        foreach (PnlSummaryGroupBy axis in axes)
        {
            foreach (KeyValuePair<(Guid? GroupId, DateOnly PeriodStart), PnlSummaryGroupAggregate> pair in merged[axis])
            {
                PnlSummaryGroup group = new PnlSummaryGroup(pair.Key.GroupId, pair.Key.PeriodStart);
                group.ApplyAggregate(pair.Value);
                groups[axis].Add(group);
            }
        }

        return groups;
    }

    /// <summary>
    /// Builds the grouped aggregate statement. Internal so tests can pin that the sums, the period
    /// buckets and every filter run in SQL rather than over a materialised stream of lines.
    /// </summary>
    internal (string Sql, object[] Parameters) BuildSummaryGroupsSql(
        Guid tenantId,
        string currency,
        PnlLineFilter filter,
        IReadOnlyList<PnlSummaryGroupBy> groupBys,
        PnlPeriodGranularity granularity,
        TaxProfileTimeline timeline)
    {
        List<object> parameters = new();

        string Parameter(object value)
        {
            parameters.Add(value);
            return "{" + (parameters.Count - 1).ToString(CultureInfo.InvariantCulture) + "}";
        }

        bool groupByChannel = groupBys.Contains(PnlSummaryGroupBy.Channel);
        bool groupByProduct = groupBys.Contains(PnlSummaryGroupBy.Product);

        string bucketExpression = granularity switch
        {
            PnlPeriodGranularity.Day => "COALESCE(l.\"SaleDate\", l.\"FinancialPeriodFrom\")",
            PnlPeriodGranularity.Week =>
                "(date_trunc('week', COALESCE(l.\"SaleDate\", l.\"FinancialPeriodFrom\")::timestamp))::date",
            PnlPeriodGranularity.Month =>
                "(date_trunc('month', COALESCE(l.\"SaleDate\", l.\"FinancialPeriodFrom\")::timestamp))::date",
            _ => "DATE '0001-01-01'",
        };

        string estimatedTaxExpression = BuildEstimatedTaxExpression(timeline, Parameter);
        string conditions = BuildLineConditions(tenantId, currency, filter, Parameter);

        string channelSelect = groupByChannel ? "\"ChannelId\"" : "NULL::uuid";
        string productSelect = groupByProduct ? "\"ProductId\"" : "NULL::uuid";
        string groupByColumns = groupByChannel
            ? groupByProduct ? "\"Bucket\", \"ChannelId\", \"ProductId\"" : "\"Bucket\", \"ChannelId\""
            : groupByProduct ? "\"Bucket\", \"ProductId\"" : "\"Bucket\"";

        string sql =
            $"""
            WITH lines AS (
                SELECT
                    COALESCE(l."SaleDate", l."FinancialPeriodFrom") AS "PeriodDate",
                    {bucketExpression} AS "Bucket",
                    r."ChannelId" AS "ChannelId",
                    COALESCE(r."ProductId", c."ProductId") AS "ProductId",
                    l."RevenueAmount" AS "RevenueAmount",
                    l."CommissionAmount" AS "CommissionAmount",
                    l."AcquiringAmount" AS "AcquiringAmount",
                    l."DeliveryFeeAmount" AS "DeliveryFeeAmount",
                    l."RefundAmount" AS "RefundAmount",
                    l."CompensationAmount" AS "CompensationAmount",
                    l."PenaltyAmount" AS "PenaltyAmount",
                    l."NetRevenueAmount" AS "NetRevenueAmount",
                    l."ControlDifferenceAmount" AS "ControlDifferenceAmount",
                    l."ProductionCostAmount" AS "ProductionCostAmount",
                    l."CompletenessState" AS "CompletenessState",
                    r."Quantity" AS "Quantity",
                    CASE
                        WHEN l."SaleDate" IS NOT NULL
                        THEN GREATEST(0, r."Quantity" - l."ReturnedQuantity")
                        ELSE 0
                    END AS "SoldUnits",
                    CASE
                        WHEN l."SaleDate" IS NOT NULL AND r."Quantity" - l."ReturnedQuantity" > 0
                        THEN CASE
                                 WHEN l."NetRevenueAmount" IS NOT NULL
                                     AND l."ProductionCostAmount" IS NOT NULL
                                     AND l."ProductionCostIsComplete" = TRUE
                                 THEN l."NetRevenueAmount" - l."ProductionCostAmount"
                                 ELSE NULL
                             END
                        ELSE l."NetRevenueAmount"
                    END AS "Margin",
                    {estimatedTaxExpression} AS "EstimatedTax"
                FROM finance."PnlLines" AS l
                INNER JOIN finance."OrderLineRefs" AS r
                    ON l."OrderLineId" = r."OrderLineId"
                    AND r."TenantId" = {Parameter(tenantId)}
                LEFT JOIN finance."OrderLineCosts" AS c
                    ON l."OrderLineId" = c."OrderLineId"
                    AND c."TenantId" = {Parameter(tenantId)}
                WHERE {conditions}
            ),
            enriched AS (
                SELECT
                    lines.*,
                    CASE
                        WHEN "Margin" IS NOT NULL AND "EstimatedTax" IS NOT NULL
                        THEN "Margin" - "EstimatedTax"
                        ELSE NULL
                    END AS "TaxAdjustedMargin"
                FROM lines
            )
            SELECT
                "Bucket" AS "PeriodStart",
                {channelSelect} AS "ChannelId",
                {productSelect} AS "ProductId",
                COUNT(*)::int AS "Lines",
                SUM("RevenueAmount") AS "RevenueAmount",
                SUM("CommissionAmount") AS "CommissionAmount",
                SUM("AcquiringAmount") AS "AcquiringAmount",
                SUM("DeliveryFeeAmount") AS "DeliveryFeeAmount",
                SUM("RefundAmount") AS "RefundAmount",
                SUM("CompensationAmount") AS "CompensationAmount",
                SUM("PenaltyAmount") AS "PenaltyAmount",
                SUM("NetRevenueAmount") AS "NetRevenueAmount",
                SUM("ProductionCostAmount") AS "ProductionCostAmount",
                SUM("EstimatedTax") AS "EstimatedTax",
                SUM("Margin") AS "Margin",
                SUM("Margin") FILTER (WHERE "SoldUnits" > 0) AS "MarginFromSalesAmount",
                SUM("Margin") FILTER (WHERE "SoldUnits" = 0) AS "MarginWithoutSaleAmount",
                SUM("TaxAdjustedMargin") AS "TaxAdjustedMargin",
                SUM("ControlDifferenceAmount") AS "ControlDifferenceAmount",
                COALESCE(SUM("Quantity"), 0)::int AS "QuantityOrdered",
                COALESCE(SUM("SoldUnits"), 0)::int AS "QuantitySold",
                COUNT(*) FILTER (WHERE "Margin" IS NOT NULL)::int AS "LinesWithMargin",
                COUNT(*) FILTER (WHERE "TaxAdjustedMargin" IS NOT NULL)::int AS "LinesWithTaxAdjustedMargin",
                COALESCE(SUM("RevenueAmount") FILTER (WHERE "Margin" IS NOT NULL), 0) AS "RevenueWithMarginAmount",
                COALESCE(SUM("ProductionCostAmount") FILTER (WHERE "Margin" IS NOT NULL), 0) AS "ProductionCostWithMarginAmount",
                COALESCE(SUM("NetRevenueAmount") FILTER (WHERE "Margin" IS NOT NULL), 0) AS "NetRevenueWithMarginAmount",
                COALESCE(SUM("RevenueAmount") FILTER (WHERE "Margin" IS NULL), 0) AS "RevenueWithoutCostAmount",
                COALESCE(SUM("NetRevenueAmount") FILTER (WHERE "Margin" IS NULL), 0) AS "NetRevenueWithoutCostAmount",
                COALESCE(SUM("RevenueAmount") FILTER (WHERE "TaxAdjustedMargin" IS NOT NULL), 0) AS "RevenueWithTaxAdjustedMarginAmount",
                COALESCE(SUM("NetRevenueAmount") FILTER (WHERE "TaxAdjustedMargin" IS NOT NULL), 0) AS "NetRevenueWithTaxAdjustedMarginAmount",
                COALESCE(SUM("RevenueAmount") FILTER (WHERE "CompletenessState" IN ('Provisional', 'Overdue')), 0) AS "ProvisionalRevenueAmount",
                COUNT(*) FILTER (WHERE "CompletenessState" = 'Overdue')::int AS "OverdueLines",
                COALESCE(SUM("RevenueAmount") FILTER (WHERE "CompletenessState" = 'Overdue'), 0) AS "OverdueRevenueAmount",
                COALESCE(SUM("RevenueAmount") FILTER (WHERE "CompletenessState" = 'ClosedWithException'), 0) AS "ClosedWithExceptionRevenueAmount",
                MAX(CASE "CompletenessState"
                        WHEN 'Overdue' THEN 3
                        WHEN 'Provisional' THEN 2
                        WHEN 'ClosedWithException' THEN 1
                        ELSE 0
                    END)::int AS "CompletenessSeverity",
                MIN("PeriodDate") AS "EarliestPeriodDate",
                MAX("PeriodDate") AS "LatestPeriodDate"
            FROM enriched
            GROUP BY {groupByColumns}
            """;

        return (sql, parameters.ToArray());
    }

    // The timeline is tiny and changes rarely, so the whole profile lookup is inlined as a CASE
    // over the ordered ValidFrom bounds. A lateral subquery over the same list would be evaluated
    // per row above the parallel scan and would also keep the aggregate from running in parallel.
    private static string BuildEstimatedTaxExpression(
        TaxProfileTimeline timeline,
        Func<object, string> parameter)
    {
        if (timeline.Profiles.Count == 0)
        {
            return "CASE WHEN l.\"SaleDate\" IS NULL THEN 0::numeric ELSE NULL END";
        }

        StringBuilder expression = new();
        expression.Append("CASE WHEN l.\"SaleDate\" IS NULL THEN 0::numeric ");
        expression.Append("WHEN l.\"RevenueAmount\" IS NULL THEN NULL ");

        for (int index = timeline.Profiles.Count - 1; index >= 0; index--)
        {
            TenantTaxProfileSnapshot profile = timeline.Profiles[index];
            string validFrom = parameter(profile.ValidFrom);
            string vat = parameter(PnlTaxCalculator.VatRate(profile.Vat));
            string rate = parameter(profile.RatePercent);

            expression.Append(
                $"WHEN l.\"SaleDate\" >= {validFrom} THEN (l.\"RevenueAmount\" - l.\"RevenueAmount\" * {vat} / (100 + {vat})) * {rate} / 100 ");
        }

        expression.Append("ELSE NULL END");

        return expression.ToString();
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<PnlChannelCoverage>> GetChannelCoverageAsync(
        Guid? channelId,
        CancellationToken cancellationToken)
    {
        EnsureTenant();

        IQueryable<PnlEntry> query = _context.PnlEntries.AsNoTracking();

        if (channelId.HasValue)
        {
            Guid channel = channelId.Value;
            query = query.Where(entry => entry.ChannelId == channel);
        }

        return await query
            .GroupBy(entry => entry.ChannelId)
            .Select(group => new PnlChannelCoverage
            {
                ChannelId = group.Key,
                CoveredThrough = group.Max(entry => entry.PeriodTo),
            })
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<PnlTaxBucket>> GetTaxBucketsAsync(
        string? currency,
        PnlLineFilter filter,
        TaxProfileTimeline timeline,
        PnlTaxBucketGrouping grouping,
        CancellationToken cancellationToken)
    {
        EnsureTenant();
        ArgumentNullException.ThrowIfNull(timeline);

        if (grouping == PnlTaxBucketGrouping.TaxProfile && string.IsNullOrEmpty(currency))
        {
            throw new ArgumentException("A currency is required for the tax profile grouping.", nameof(currency));
        }

        (string sql, object[] parameters) = BuildTaxBucketsSql(
            _tenantContext.TenantId!.Value,
            currency,
            filter,
            timeline,
            grouping);

        if (string.IsNullOrEmpty(sql))
        {
            return Array.Empty<PnlTaxBucket>();
        }

        List<PnlTaxBucket> buckets = await _context.Database
            .SqlQueryRaw<PnlTaxBucket>(sql, parameters)
            .ToListAsync(cancellationToken);

        return buckets.Where(bucket => bucket.Lines > 0).ToList();
    }

    /// <summary>
    /// Builds the tax bucket statement: one grouped select per profile version, each covering the
    /// sale dates the version applies to. Internal so tests can pin the profile ranges and the sums.
    /// </summary>
    internal (string Sql, object[] Parameters) BuildTaxBucketsSql(
        Guid tenantId,
        string? currency,
        PnlLineFilter filter,
        TaxProfileTimeline timeline,
        PnlTaxBucketGrouping grouping)
    {
        List<object> parameters = new();

        string Parameter(object value)
        {
            parameters.Add(value);
            return "{" + (parameters.Count - 1).ToString(CultureInfo.InvariantCulture) + "}";
        }

        if (timeline.Profiles.Count == 0)
        {
            return (string.Empty, parameters.ToArray());
        }

        bool groupDaily = grouping == PnlTaxBucketGrouping.DailyChannelCurrency;
        string conditions = BuildLineConditions(tenantId, currency, filter, Parameter);
        List<string> selects = new();

        for (int index = 0; index < timeline.Profiles.Count; index++)
        {
            TenantTaxProfileSnapshot profile = timeline.Profiles[index];
            string validFrom = Parameter(profile.ValidFrom);
            string rate = Parameter(profile.RatePercent);
            string vat = Parameter(PnlTaxCalculator.VatRate(profile.Vat));
            string upperBound = index + 1 < timeline.Profiles.Count
                ? $" AND \"SaleDate\" < {Parameter(timeline.Profiles[index + 1].ValidFrom)}"
                : string.Empty;
            string groupedColumns = groupDaily
                ? "\n                    \"SaleDate\" AS \"PeriodDate\","
                    + "\n                    \"ChannelId\" AS \"ChannelId\","
                    + "\n                    \"Currency\" AS \"Currency\","
                : "\n                    NULL::date AS \"PeriodDate\","
                    + "\n                    NULL::uuid AS \"ChannelId\","
                    + "\n                    NULL::text AS \"Currency\",";
            string groupByClause = groupDaily
                ? "\n                GROUP BY \"SaleDate\", \"ChannelId\", \"Currency\""
                : string.Empty;

            selects.Add(
                $"""
                SELECT{groupedColumns}
                    {rate}::numeric AS "UsnRatePercent",
                    {vat}::numeric AS "VatRatePercent",
                    COUNT(*)::int AS "Lines",
                    COALESCE(SUM("RevenueAmount"), 0)::numeric AS "RevenueAmount",
                    COALESCE(SUM("RevenueAmount" * {vat} / (100 + {vat})), 0)::numeric AS "VatAmount",
                    COALESCE(SUM(("RevenueAmount" - "RevenueAmount" * {vat} / (100 + {vat})) * {rate} / 100), 0)::numeric AS "UsnAmount"
                FROM lines
                WHERE "SaleDate" >= {validFrom}{upperBound}{groupByClause}
                """);
        }

        string sql =
            $"""
            WITH lines AS (
                SELECT
                    l."SaleDate" AS "SaleDate",
                    r."ChannelId" AS "ChannelId",
                    l."Currency" AS "Currency",
                    l."RevenueAmount" AS "RevenueAmount"
                FROM finance."PnlLines" AS l
                INNER JOIN finance."OrderLineRefs" AS r
                    ON l."OrderLineId" = r."OrderLineId"
                    AND r."TenantId" = {Parameter(tenantId)}
                LEFT JOIN finance."OrderLineCosts" AS c
                    ON l."OrderLineId" = c."OrderLineId"
                    AND c."TenantId" = {Parameter(tenantId)}
                WHERE {conditions} AND l."SaleDate" IS NOT NULL AND l."RevenueAmount" IS NOT NULL
            )
            {string.Join("\nUNION ALL\n", selects)}
            """;

        return (sql, parameters.ToArray());
    }

    private static string BuildLineConditions(
        Guid tenantId,
        string? currency,
        PnlLineFilter filter,
        Func<object, string> parameter)
    {
        StringBuilder conditions = new();
        conditions.Append($"l.\"TenantId\" = {parameter(tenantId)}");

        if (!string.IsNullOrEmpty(currency))
        {
            conditions.Append($" AND l.\"Currency\" = {parameter(currency)}");
        }

        if (filter.ChannelId.HasValue)
        {
            conditions.Append($" AND r.\"ChannelId\" = {parameter(filter.ChannelId.Value)}");
        }

        if (filter.ProductId.HasValue)
        {
            conditions.Append($" AND COALESCE(r.\"ProductId\", c.\"ProductId\") = {parameter(filter.ProductId.Value)}");
        }

        if (filter.ProductIds is { Count: > 0 })
        {
            List<string> placeholders = filter.ProductIds.Select(id => parameter(id)).ToList();
            conditions.Append(
                $" AND COALESCE(r.\"ProductId\", c.\"ProductId\") IN ({string.Join(", ", placeholders)})");
        }

        if (filter.ChannelProductId.HasValue)
        {
            conditions.Append($" AND r.\"ChannelProductId\" = {parameter(filter.ChannelProductId.Value)}");
        }

        if (filter.From.HasValue)
        {
            conditions.Append(
                $" AND COALESCE(l.\"SaleDate\", l.\"FinancialPeriodFrom\") >= {parameter(filter.From.Value)}");
        }

        if (filter.To.HasValue)
        {
            conditions.Append(
                $" AND COALESCE(l.\"SaleDate\", l.\"FinancialPeriodFrom\") <= {parameter(filter.To.Value)}");
        }

        if (filter.State.HasValue)
        {
            conditions.Append($" AND l.\"State\" = {parameter(filter.State.Value.ToString())}");
        }

        if (filter.CompletenessStates is { Count: > 0 })
        {
            List<string> placeholders = filter.CompletenessStates.Select(state => parameter(state.ToString())).ToList();
            conditions.Append($" AND l.\"CompletenessState\" IN ({string.Join(", ", placeholders)})");
        }

        conditions.Append(" AND COALESCE(l.\"SaleDate\", l.\"FinancialPeriodFrom\") IS NOT NULL");

        return conditions.ToString();
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<PnlProductAdjustment>> GetProductAdjustmentsAsync(
        PnlLineFilter filter,
        CancellationToken cancellationToken)
    {
        EnsureTenant();

        if (filter.State.HasValue && filter.State.Value != PnlLineState.Calculated)
        {
            return Array.Empty<PnlProductAdjustment>();
        }

        if (filter.CompletenessStates is { Count: > 0 }
            && !filter.CompletenessStates.Contains(PnlLineCompleteness.Complete))
        {
            return Array.Empty<PnlProductAdjustment>();
        }

        // A product-level adjustment needs a product identity; a fine without one has no product
        // to be attributed to and stays in the journal as suspense.
        IQueryable<PnlEntry> query = _context.PnlEntries
            .AsNoTracking()
            .Where(e =>
                e.SupersededByEntryId == null
                && e.Type == PnlEntryType.Penalty
                && e.ExternalProductId != string.Empty);

        if (filter.ChannelId.HasValue)
        {
            Guid channelId = filter.ChannelId.Value;
            query = query.Where(e => e.ChannelId == channelId);
        }

        if (filter.From.HasValue)
        {
            DateOnly from = filter.From.Value;
            query = query.Where(e => e.DocumentDate >= from);
        }

        if (filter.To.HasValue)
        {
            DateOnly to = filter.To.Value;
            query = query.Where(e => e.DocumentDate <= to);
        }

        List<PnlEntry> entries = await query.ToListAsync(cancellationToken);

        if (entries.Count == 0)
        {
            return Array.Empty<PnlProductAdjustment>();
        }

        List<AttributionCandidate> candidates = await BuildAttributionCandidatesQuery(entries)
            .ToListAsync(cancellationToken);

        PnlEntryAttributionResult attribution = PnlEntryAttribution.Attribute(entries, candidates);
        List<PnlEntry> unmatched = attribution.UnmatchedEntries.ToList();

        if (unmatched.Count == 0)
        {
            return Array.Empty<PnlProductAdjustment>();
        }

        Dictionary<(Guid ChannelId, string ExternalProductId), (Guid? ProductId, Guid? ChannelProductId)> links =
            await LoadProductLinksAsync(unmatched, cancellationToken);

        Dictionary<
            (Guid ChannelId, string Currency, Guid? ProductId, Guid? ChannelProductId, DateOnly PeriodDate),
            (decimal Amount, PnlEntry First)> groups = new();

        foreach (PnlEntry entry in unmatched)
        {
            links.TryGetValue(
                (entry.ChannelId, entry.ExternalProductId),
                out (Guid? ProductId, Guid? ChannelProductId) link);

            Guid? productId = link.ProductId;
            Guid? channelProductId = link.ChannelProductId;

            if (filter.ProductId.HasValue && productId != filter.ProductId.Value)
            {
                continue;
            }

            if (filter.ProductIds is { Count: > 0 }
                && (!productId.HasValue || !filter.ProductIds.Contains(productId.Value)))
            {
                continue;
            }

            if (filter.ChannelProductId.HasValue && channelProductId != filter.ChannelProductId.Value)
            {
                continue;
            }

            decimal signed = entry.Direction == PnlEntryDirection.Expense ? -entry.Amount : entry.Amount;
            (Guid ChannelId, string Currency, Guid? ProductId, Guid? ChannelProductId, DateOnly PeriodDate) key = (
                entry.ChannelId,
                entry.Currency,
                productId,
                channelProductId,
                entry.DocumentDate);

            if (groups.TryGetValue(key, out (decimal Amount, PnlEntry First) existing))
            {
                groups[key] = (existing.Amount + signed, existing.First);
            }
            else
            {
                groups.Add(key, (signed, entry));
            }
        }

        return groups
            .OrderBy(pair => pair.Key.PeriodDate)
            .ThenBy(pair => pair.Key.ChannelId)
            .ThenBy(pair => pair.Key.Currency, StringComparer.Ordinal)
            .Select(pair => new PnlProductAdjustment
            {
                ChannelId = pair.Key.ChannelId,
                ProductId = pair.Key.ProductId,
                ChannelProductId = pair.Key.ChannelProductId,
                ExternalProductId = pair.Value.First.ExternalProductId,
                Currency = pair.Key.Currency,
                PeriodDate = pair.Key.PeriodDate,
                PenaltyAmount = pair.Value.Amount,
            })
            .ToList();
    }

    /// <summary>
    /// Resolves the channel product and the catalogue product of the given fines from the order
    /// lines of the same product. A product that never sold through the channel has no order line
    /// and stays without a catalogue link.
    /// </summary>
    private async Task<Dictionary<(Guid ChannelId, string ExternalProductId), (Guid? ProductId, Guid? ChannelProductId)>> LoadProductLinksAsync(
        IReadOnlyCollection<PnlEntry> entries,
        CancellationToken cancellationToken)
    {
        List<Guid> channelIds = entries.Select(e => e.ChannelId).Distinct().ToList();
        List<string> externalProductIds = entries
            .Select(e => e.ExternalProductId)
            .Where(id => !string.IsNullOrEmpty(id))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        Dictionary<(Guid ChannelId, string ExternalProductId), (Guid? ProductId, Guid? ChannelProductId)> links = new();

        if (externalProductIds.Count == 0)
        {
            return links;
        }

        var representatives = await _context.OrderLineRefs
            .AsNoTracking()
            .Where(r => channelIds.Contains(r.ChannelId)
                && externalProductIds.Contains(r.ExternalProductId)
                && (r.ProductId != null || r.ChannelProductId != null))
            .GroupBy(r => new { r.ChannelId, r.ExternalProductId })
            .Select(group => new
            {
                group.Key.ChannelId,
                group.Key.ExternalProductId,
                Representative = group
                    .OrderBy(r => r.ProductId == null ? 1 : 0)
                    .ThenBy(r => r.ChannelProductId == null ? 1 : 0)
                    .ThenByDescending(r => r.UpdatedAt)
                    .ThenBy(r => r.OrderLineId)
                    .Select(r => new { r.ProductId, r.ChannelProductId })
                    .FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);

        foreach (var representative in representatives)
        {
            if (representative.Representative != null)
            {
                links[(representative.ChannelId, representative.ExternalProductId)] = (
                    representative.Representative.ProductId,
                    representative.Representative.ChannelProductId);
            }
        }

        return links;
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<PnlCurrencyExclusion>> GetCurrencyExclusionsAsync(
        string currency,
        PnlLineFilter filter,
        CancellationToken cancellationToken)
    {
        EnsureTenant();

        // One aggregate statement over the same filters the report used: the money the reader cannot
        // see is the money of the very lines a single-currency total left out.
        return await BuildFilteredQuery(filter)
            .Where(row => row.Currency != currency)
            .GroupBy(row => row.Currency)
            .Select(group => new PnlCurrencyExclusion
            {
                Currency = group.Key,
                Lines = group.Count(),
                RevenueAmount = group.Sum(row => row.RevenueAmount ?? 0m),
            })
            .OrderBy(exclusion => exclusion.Currency)
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<PnlDiagnosticsResult> GetDiagnosticsAsync(
        string currency,
        Guid? channelId,
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken)
    {
        // Every figure below is read in the reporting currency only: the diagnostics are compared
        // with a single-currency summary, so counting or summing another currency here would make
        // the two disagree. The other currencies are reported as exclusions at the end.
        IQueryable<PnlEntry> entryQuery = _context.PnlEntries
            .AsNoTracking()
            .Where(e =>
                e.SupersededByEntryId == null
                && e.Currency == currency
                && e.DocumentDate >= from
                && e.DocumentDate <= to);

        if (channelId.HasValue)
        {
            Guid channel = channelId.Value;
            entryQuery = entryQuery.Where(e => e.ChannelId == channel);
        }

        List<PnlEntry> entries = await entryQuery.ToListAsync(cancellationToken);

        List<AttributionCandidate> candidates = await BuildAttributionCandidatesQuery(entries)
            .ToListAsync(cancellationToken);

        PnlEntryAttributionResult attribution = PnlEntryAttribution.Attribute(entries, candidates);

        IQueryable<PnlLine> periodLines = BuildPeriodLines(currency, channelId, from, to);

        List<decimal> differences = await periodLines
            .Where(l => l.ControlDifferenceAmount != null)
            .Select(l => l.ControlDifferenceAmount!.Value)
            .ToListAsync(cancellationToken);

        // Not an attribution gap: these lines are already closed with money, they just carry no
        // catalogue product yet — either Catalog has not resolved the cost or the channel product is
        // not linked. Surfacing the count and the revenue keeps that money visible instead of
        // letting it silently sit outside every per-product view.
        List<decimal?> unlinkedRevenue = await BuildFilteredQuery(
                new PnlLineFilter { ChannelId = channelId, From = from, To = to })
            .Where(row => row.Currency == currency && row.ProductId == null)
            .Select(row => row.RevenueAmount)
            .ToListAsync(cancellationToken);

        // Counted one state at a time: three cheap counts are more predictable than a grouped
        // projection over an enum stored by name.
        int provisionalLines = await periodLines
            .CountAsync(l => l.CompletenessState == PnlLineCompleteness.Provisional, cancellationToken);

        int overdueLines = await periodLines
            .CountAsync(l => l.CompletenessState == PnlLineCompleteness.Overdue, cancellationToken);

        int closedWithExceptionLines = await periodLines
            .CountAsync(l => l.CompletenessState == PnlLineCompleteness.ClosedWithException, cancellationToken);

        // The estimated gap is a size, not a booked amount: it only covers expectations whose
        // product has enough comparable history to be estimated at all.
        IQueryable<PnlLine> soldLines = periodLines.Where(l => l.SaleDate != null);

        List<decimal> estimates = await _context.PnlLineExpectations
            .AsNoTracking()
            .Where(e => e.State == PnlExpectationState.Expected || e.State == PnlExpectationState.Overdue)
            .Where(e => soldLines.Any(l => l.OrderLineId == e.OrderLineId))
            .Select(e => e.AmountEstimate)
            .Where(a => a != null)
            .Select(a => a!.Value)
            .ToListAsync(cancellationToken);

        PnlLineFilter periodFilter = new PnlLineFilter { ChannelId = channelId, From = from, To = to };

        IReadOnlyList<PnlCurrencyExclusion> excludedCurrencies = await GetCurrencyExclusionsAsync(
            currency,
            periodFilter,
            cancellationToken);
        IReadOnlyList<PnlProductAdjustment> productAdjustments = await GetProductAdjustmentsAsync(
            periodFilter,
            cancellationToken);
        List<PnlCurrencyExclusion> mergedExclusions = PnlProductAdjustmentExclusions.Merge(
            excludedCurrencies,
            productAdjustments,
            currency);

        return new PnlDiagnosticsResult
        {
            Currency = currency,
            UnattributedEntries = attribution.UnmatchedEntries.Count,
            AmbiguousAttributions = attribution.AmbiguousAttributions,
            ControlDifference = differences.Sum(),
            LinesWithOpenControlDifference = differences.Count(d => Math.Abs(d) > 0.01m),
            LinesWithoutProductLink = unlinkedRevenue.Count,
            UnlinkedRevenueAmount = unlinkedRevenue.Where(r => r.HasValue).Sum(r => r!.Value),
            ProvisionalLines = provisionalLines,
            OverdueLines = overdueLines,
            ClosedWithExceptionLines = closedWithExceptionLines,
            EstimatedMissingAmount = estimates.Sum(),
            ExcludedByCurrency = mergedExclusions.Sum(exclusion => exclusion.Lines),
            ExcludedCurrencies = mergedExclusions,
        };
    }

    /// <summary>
    /// Builds the order line facts the period's entries can match. Internal so tests can assert the
    /// narrowing runs as a SQL filter instead of reading every line of the tenant.
    /// </summary>
    internal IQueryable<AttributionCandidate> BuildAttributionCandidatesQuery(IReadOnlyCollection<PnlEntry> entries)
    {
        IQueryable<OrderLineRef> references = _context.OrderLineRefs.AsNoTracking();

        if (entries.Count == 0)
        {
            return references.Where(reference => false).Select(ToCandidate);
        }

        List<Guid> channelIds = entries.Select(entry => entry.ChannelId).Distinct().ToList();

        List<string> externalLineIds = entries
            .Where(entry => !string.IsNullOrEmpty(entry.ExternalLineId))
            .Select(entry => entry.ExternalLineId!)
            .Distinct()
            .ToList();

        List<string> externalOrderIds = entries
            .Where(entry => string.IsNullOrEmpty(entry.ExternalLineId) && !string.IsNullOrEmpty(entry.ExternalOrderId))
            .Select(entry => entry.ExternalOrderId!)
            .Distinct()
            .ToList();

        references = references.Where(reference => channelIds.Contains(reference.ChannelId));

        // The channel and the identity are filtered as two independent sets: a channel/id pair that
        // never co-occurs still survives the filter. That only enlarges the candidate set — the
        // attribution narrows by the exact key in memory, so no entry is matched that should not be.
        if (externalLineIds.Count > 0 && externalOrderIds.Count > 0)
        {
            references = references.Where(reference =>
                externalLineIds.Contains(reference.ExternalLineId!)
                || externalOrderIds.Contains(reference.ExternalOrderId));
        }
        else if (externalLineIds.Count > 0)
        {
            references = references.Where(reference => externalLineIds.Contains(reference.ExternalLineId!));
        }
        else if (externalOrderIds.Count > 0)
        {
            references = references.Where(reference => externalOrderIds.Contains(reference.ExternalOrderId));
        }
        else
        {
            return references.Where(reference => false).Select(ToCandidate);
        }

        return references.Select(ToCandidate);
    }

    /// <summary>
    /// Builds the P&amp;L rows of one currency. Internal so tests can assert the SQL EF Core
    /// produces for the joins and the filters.
    /// </summary>
    internal IQueryable<PnlLineRow> BuildLinesQuery(string currency, PnlLineFilter filter)
    {
        return BuildFilteredQuery(filter).Where(row => row.Currency == currency);
    }

    /// <summary>
    /// Builds one ordered and cursored page of P&amp;L rows. Internal so tests can assert that the
    /// ordering and the keyset predicate run in SQL.
    /// </summary>
    internal IQueryable<PnlLineRow> BuildPageQuery(
        string currency,
        PnlLineFilter filter,
        PnlLineSort sort,
        PnlLineCursor? after)
    {
        return ApplySort(ApplyCursor(BuildLinesQuery(currency, filter), sort, after), sort);
    }

    /// <summary>
    /// Orders the page by the requested key and then by the identifier, which keeps the order total
    /// and therefore the keyset stable when the key value repeats.
    /// </summary>
    /// <remarks>
    /// Rows with an unknown key form one block at the end of the page in both directions. PostgreSQL
    /// would put them first when descending and last when ascending, and a page that opens with
    /// unknown margins hides the figures the reader asked for; the explicit block also makes the
    /// order the same whatever the provider does.
    /// </remarks>
    private static IOrderedQueryable<PnlLineRow> ApplySort(IQueryable<PnlLineRow> query, PnlLineSort sort)
    {
        return sort.Key switch
        {
            PnlLineSortKey.Margin => sort.Descending
                ? query.OrderBy(row => row.MarginAmount == null)
                    .ThenByDescending(row => row.MarginAmount)
                    .ThenBy(row => row.Id)
                : query.OrderBy(row => row.MarginAmount == null)
                    .ThenBy(row => row.MarginAmount)
                    .ThenBy(row => row.Id),
            _ => sort.Descending
                ? query.OrderBy(row => row.PeriodDate == null)
                    .ThenByDescending(row => row.PeriodDate)
                    .ThenBy(row => row.Id)
                : query.OrderBy(row => row.PeriodDate == null)
                    .ThenBy(row => row.PeriodDate)
                    .ThenBy(row => row.Id),
        };
    }

    /// <summary>
    /// Narrows the query to the rows that follow the cursor in the requested order.
    /// </summary>
    /// <remarks>
    /// The key is read at the position of the row the token points at, not in memory: the predicate
    /// has to reach the database, otherwise a page would be cut from the whole tenant. A null key
    /// value is a real position — an unknown margin — and its block comes last in both directions,
    /// so a cursor inside a known value still lets the unknown rows through.
    /// </remarks>
    private static IQueryable<PnlLineRow> ApplyCursor(
        IQueryable<PnlLineRow> query,
        PnlLineSort sort,
        PnlLineCursor? after)
    {
        if (after == null)
        {
            return query;
        }

        Guid id = after.Id;

        if (sort.Key == PnlLineSortKey.Margin)
        {
            decimal? value = after.MarginValue;

            if (value == null)
            {
                return query.Where(row => row.MarginAmount == null && row.Id.CompareTo(id) > 0);
            }

            decimal margin = value.Value;

            return sort.Descending
                ? query.Where(row =>
                    row.MarginAmount == null
                    || row.MarginAmount < margin
                    || (row.MarginAmount == margin && row.Id.CompareTo(id) > 0))
                : query.Where(row =>
                    row.MarginAmount == null
                    || row.MarginAmount > margin
                    || (row.MarginAmount == margin && row.Id.CompareTo(id) > 0));
        }

        DateOnly? date = after.DateValue;

        if (date == null)
        {
            return query.Where(row => row.PeriodDate == null && row.Id.CompareTo(id) > 0);
        }

        DateOnly periodDate = date.Value;

        return sort.Descending
            ? query.Where(row =>
                row.PeriodDate == null
                || row.PeriodDate < periodDate
                || (row.PeriodDate == periodDate && row.Id.CompareTo(id) > 0))
            : query.Where(row =>
                row.PeriodDate == null
                || row.PeriodDate > periodDate
                || (row.PeriodDate == periodDate && row.Id.CompareTo(id) > 0));
    }

    /// <summary>
    /// Builds the lines of one reporting currency and period, optionally narrowed to a channel. The
    /// channel lives on the order line reference, so the narrowing is an EXISTS instead of a join:
    /// the counts keep their shape and a line without a reference is not dropped when no channel is
    /// selected.
    /// </summary>
    private IQueryable<PnlLine> BuildPeriodLines(
        string currency,
        Guid? channelId,
        DateOnly from,
        DateOnly to)
    {
        IQueryable<PnlLine> lines = _context.PnlLines
            .AsNoTracking()
            .Where(l =>
                l.Currency == currency
                && (l.SaleDate ?? l.FinancialPeriodFrom) >= from
                && (l.SaleDate ?? l.FinancialPeriodFrom) <= to);

        if (channelId.HasValue)
        {
            Guid channel = channelId.Value;
            lines = lines.Where(l =>
                _context.OrderLineRefs.Any(r => r.OrderLineId == l.OrderLineId && r.ChannelId == channel));
        }

        return lines;
    }

    /// <summary>Builds the joined and filtered rows without the currency restriction.</summary>
    internal IQueryable<PnlLineRow> BuildFilteredQuery(PnlLineFilter filter)
    {
        return ApplyFilters(BuildProjection(), filter);
    }

    private IQueryable<PnlLineRow> BuildProjection()
    {
        return from line in _context.PnlLines.AsNoTracking()
               join reference in _context.OrderLineRefs.AsNoTracking()
                   on line.OrderLineId equals reference.OrderLineId
               join cost in _context.OrderLineCosts.AsNoTracking()
                   on line.OrderLineId equals cost.OrderLineId into costs
               from cost in costs.DefaultIfEmpty()
               select new PnlLineRow
               {
                   Id = line.Id,
                   OrderLineId = line.OrderLineId,
                   ExternalOrderId = reference.ExternalOrderId,
                   ExternalLineId = reference.ExternalLineId,
                   ExternalProductId = reference.ExternalProductId,
                   OrderDate = reference.OrderDate,
                   ChannelId = reference.ChannelId,
                   // The product comes from the order line projection so a line without a cost fact
                   // (including a non-buyout with no sale) stays attributed to its product. The cost
                   // fact is a fallback for rows written before the projection carried the product.
                   ProductId = reference.ProductId ?? (cost == null ? null : cost.ProductId),
                   ChannelProductId = reference.ChannelProductId,
                   // The ordered units come from the reference the join already reads: no extra
                   // round trip and no second source of the same fact.
                   Quantity = reference.Quantity,
                   ReturnedQuantity = line.ReturnedQuantity,
                   Currency = line.Currency,
                   SaleDate = line.SaleDate,
                   // A line that never sold still has money on it: a non-buyout carries only its
                   // delivery charge. Its sale date is null, so the period the charge belongs to is
                   // the one written from its documents. Without this the line would be invisible to
                   // every from/to filter and to the summary.
                   PeriodDate = line.SaleDate ?? line.FinancialPeriodFrom,
                   State = line.State,
                   CostStatus = cost == null ? null : cost.Status,
                   RevenueAmount = line.RevenueAmount,
                   CommissionAmount = line.CommissionAmount,
                   AcquiringAmount = line.AcquiringAmount,
                   DeliveryFeeAmount = line.DeliveryFeeAmount,
                   RefundAmount = line.RefundAmount,
                   CompensationAmount = line.CompensationAmount,
                   PenaltyAmount = line.PenaltyAmount,
                   NetRevenueAmount = line.NetRevenueAmount,
                   ControlTotalAmount = line.ControlTotalAmount,
                   ControlDifferenceAmount = line.ControlDifferenceAmount,
                   ProductionCostAmount = line.ProductionCostAmount,
                   ProductionCostIsComplete = line.ProductionCostIsComplete,
                   // The ordering key of the margin sort, written as the same rule
                   // PnlTaxCalculator.LineMargin applies in memory: a line that never sold has no
                   // cost of goods, so its result is the net revenue, while a sold line needs a
                   // complete cost fact and is unknown without it. A margin built on a partial cost
                   // would be an overstated figure, not a conservative one.
                   MarginAmount =
                       line.SaleDate == null || reference.Quantity - line.ReturnedQuantity <= 0
                           ? line.NetRevenueAmount
                           : line.ProductionCostIsComplete == true
                               && line.NetRevenueAmount != null
                               && line.ProductionCostAmount != null
                                   ? line.NetRevenueAmount - line.ProductionCostAmount
                                   : null,
                   CompletenessState = line.CompletenessState,
                   MissingDocumentTypes = line.MissingDocumentTypes,
                   ExpectedBy = line.ExpectedBy,
               };
    }

    private static IQueryable<PnlLineRow> ApplyFilters(IQueryable<PnlLineRow> query, PnlLineFilter filter)
    {
        if (filter.ChannelId.HasValue)
        {
            Guid channelId = filter.ChannelId.Value;
            query = query.Where(row => row.ChannelId == channelId);
        }

        if (filter.ProductId.HasValue)
        {
            Guid productId = filter.ProductId.Value;
            query = query.Where(row => row.ProductId == productId);
        }

        if (filter.ProductIds is { Count: > 0 })
        {
            List<Guid> productIds = filter.ProductIds.ToList();
            query = query.Where(row => row.ProductId.HasValue && productIds.Contains(row.ProductId.Value));
        }

        if (filter.ChannelProductId.HasValue)
        {
            Guid channelProductId = filter.ChannelProductId.Value;
            query = query.Where(row => row.ChannelProductId == channelProductId);
        }

        if (filter.From.HasValue)
        {
            DateOnly from = filter.From.Value;
            query = query.Where(row => row.PeriodDate >= from);
        }

        if (filter.To.HasValue)
        {
            DateOnly to = filter.To.Value;
            query = query.Where(row => row.PeriodDate <= to);
        }

        if (filter.State.HasValue)
        {
            PnlLineState state = filter.State.Value;
            query = query.Where(row => row.State == state);
        }

        if (filter.CompletenessStates is { Count: > 0 })
        {
            List<PnlLineCompleteness> states = filter.CompletenessStates.ToList();
            query = query.Where(row => states.Contains(row.CompletenessState));
        }

        return query;
    }

    private void EnsureTenant()
    {
        if (_tenantContext.TenantId is null)
        {
            throw new InvalidOperationException("Cannot read P&L lines without a resolved tenant.");
        }
    }
}
