using System.Globalization;
using Delobytes.App.Backend.Contracts.Accounting;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Finance.Application.Aggregation;
using Delobytes.App.Backend.Finance.Application.Interfaces;
using Delobytes.App.Backend.Finance.Application.Models;
using Delobytes.App.Backend.Finance.Application.Queries;
using Delobytes.App.Backend.Finance.Application.ReadModels;
using Delobytes.App.Backend.Finance.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Delobytes.App.Backend.Finance.Infrastructure.Persistence.Stores;

/// <summary>
/// EF Core implementation of <see cref="IPnlAggregateStore"/>.
/// </summary>
public class PnlAggregateStore : IPnlAggregateStore
{
    private readonly FinanceDbContext _context;
    private readonly ITenantContext _tenantContext;
    private readonly IPnlReadStore _readStore;

    /// <param name="context">Finance database context.</param>
    /// <param name="tenantContext">Tenant context used for the rebuild lock key.</param>
    /// <param name="readStore">Read store that folds the lines identically to the live summary.</param>
    public PnlAggregateStore(FinanceDbContext context, ITenantContext tenantContext, IPnlReadStore readStore)
    {
        _context = context;
        _tenantContext = tenantContext;
        _readStore = readStore;
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<string>> GetCurrenciesAsync(
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken)
    {
        List<string> currencies = await _context.PnlLines
            .AsNoTracking()
            .Where(line => (line.SaleDate ?? line.FinancialPeriodFrom) >= from
                && (line.SaleDate ?? line.FinancialPeriodFrom) <= to)
            .Select(line => line.Currency)
            .Distinct()
            .OrderBy(currency => currency)
            .ToListAsync(cancellationToken);

        return currencies;
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<PnlDailyAggregate>> LoadDailyAggregatesAsync(
        DateOnly from,
        DateOnly to,
        string currency,
        TaxProfileTimeline timeline,
        CancellationToken cancellationToken)
    {
        PnlLineFilter filter = new() { From = from, To = to };

        IReadOnlyDictionary<PnlSummaryGroupBy, List<PnlSummaryGroup>> groups =
            await _readStore.GetSummaryGroupsAsync(
                currency,
                filter,
                new[] { PnlSummaryGroupBy.Channel },
                PnlPeriodGranularity.Day,
                timeline,
                cancellationToken);

        List<PnlDailyAggregate> aggregates = new();

        if (!groups.TryGetValue(PnlSummaryGroupBy.Channel, out List<PnlSummaryGroup>? channelGroups))
        {
            return aggregates;
        }

        foreach (PnlSummaryGroup group in channelGroups)
        {
            PnlSummaryRowView row = group.Build(
                PnlSummaryGroupBy.Channel,
                group.PeriodStart,
                group.PeriodStart,
                isPartial: false);

            aggregates.Add(new PnlDailyAggregate
            {
                ChannelId = group.GroupId ?? Guid.Empty,
                PeriodDate = group.PeriodStart,
                Currency = currency,
                Lines = row.Lines,
                RevenueAmount = row.RevenueAmount,
                CommissionAmount = row.CommissionAmount,
                AcquiringAmount = row.AcquiringAmount,
                DeliveryFeeAmount = row.DeliveryFeeAmount,
                RefundAmount = row.RefundAmount,
                CompensationAmount = row.CompensationAmount,
                PenaltyAmount = row.PenaltyAmount,
                NetRevenueAmount = row.NetRevenueAmount,
                ProductionCostAmount = row.ProductionCostAmount,
                EstimatedTax = row.EstimatedTax,
                Margin = row.Margin,
                MarginFromSalesAmount = row.MarginFromSalesAmount,
                MarginWithoutSaleAmount = row.MarginWithoutSaleAmount,
                TaxAdjustedMargin = row.TaxAdjustedMargin,
                ControlDifferenceAmount = row.ControlDifferenceAmount,
                RevenueWithMarginAmount = row.RevenueWithMarginAmount,
                ProductionCostWithMarginAmount = row.ProductionCostWithMarginAmount,
                RevenueWithoutCostAmount = row.RevenueWithoutCostAmount,
                NetRevenueWithMarginAmount = row.NetRevenueWithMarginAmount,
                NetRevenueWithoutCostAmount = row.NetRevenueWithoutCostAmount,
                RevenueWithTaxAdjustedMarginAmount = row.RevenueWithTaxAdjustedMarginAmount,
                NetRevenueWithTaxAdjustedMarginAmount = row.NetRevenueWithTaxAdjustedMarginAmount,
                ProvisionalRevenueAmount = row.ProvisionalRevenueAmount,
                OverdueRevenueAmount = row.OverdueRevenueAmount,
                ClosedWithExceptionRevenueAmount = row.ClosedWithExceptionRevenueAmount,
                QuantityOrdered = row.QuantityOrdered,
                QuantitySold = row.QuantitySold,
                LinesWithMargin = row.LinesWithMargin,
                LinesWithTaxAdjustedMargin = row.LinesWithTaxAdjustedMargin,
                OverdueLines = row.OverdueLines,
                CompletenessState = row.CompletenessState,
            });
        }

        return aggregates;
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<PnlDailyTaxBucketData>> LoadDailyTaxBucketsAsync(
        DateOnly from,
        DateOnly to,
        TaxProfileTimeline timeline,
        CancellationToken cancellationToken)
    {
        EnsureTenantContext();
        ArgumentNullException.ThrowIfNull(timeline);

        (string sql, object[] parameters) = BuildDailyTaxBucketsSql(
            _tenantContext.TenantId!.Value,
            from,
            to,
            timeline);

        if (string.IsNullOrEmpty(sql))
        {
            return Array.Empty<PnlDailyTaxBucketData>();
        }

        return await _context.Database
            .SqlQueryRaw<PnlDailyTaxBucketData>(sql, parameters)
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Builds the daily tax bucket statement: one grouped select per profile version, each covering
    /// the sale dates the version applies to, split by sale date, channel and currency.
    /// </summary>
    internal (string Sql, object[] Parameters) BuildDailyTaxBucketsSql(
        Guid tenantId,
        DateOnly from,
        DateOnly to,
        TaxProfileTimeline timeline)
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

            selects.Add(
                $"""
                SELECT
                    "SaleDate" AS "PeriodDate",
                    "ChannelId" AS "ChannelId",
                    "Currency" AS "Currency",
                    {rate}::numeric AS "UsnRatePercent",
                    {vat}::numeric AS "VatRatePercent",
                    COUNT(*)::int AS "Lines",
                    COALESCE(SUM("RevenueAmount"), 0)::numeric AS "RevenueAmount",
                    COALESCE(SUM("RevenueAmount" * {vat} / (100 + {vat})), 0)::numeric AS "VatAmount",
                    COALESCE(SUM(("RevenueAmount" - "RevenueAmount" * {vat} / (100 + {vat})) * {rate} / 100), 0)::numeric AS "UsnAmount"
                FROM lines
                WHERE "SaleDate" >= {validFrom}{upperBound}
                GROUP BY "SaleDate", "ChannelId", "Currency"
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
                WHERE l."TenantId" = {Parameter(tenantId)}
                    AND l."SaleDate" IS NOT NULL
                    AND l."RevenueAmount" IS NOT NULL
                    AND l."SaleDate" >= {Parameter(from)}
                    AND l."SaleDate" <= {Parameter(to)}
            )
            {string.Join("\nUNION ALL\n", selects)}
            """;

        return (sql, parameters.ToArray());
    }

    /// <inheritdoc/>
    public async Task ReplaceRangeAsync(
        DateOnly from,
        DateOnly to,
        IReadOnlyList<PnlDailyAggregate> aggregates,
        IReadOnlyList<PnlDailyTaxBucket> taxBuckets,
        CancellationToken cancellationToken)
    {
        Guid tenantId = _tenantContext.TenantId
            ?? throw new InvalidOperationException("Tenant is not resolved for the aggregate rebuild.");

        await using IDbContextTransaction transaction = await _context.Database.BeginTransactionAsync(cancellationToken);

        string lockKey = $"{tenantId:N}:pnl-aggregates";
        await _context.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 0))",
            cancellationToken);

        await _context.PnlDailyAggregates
            .Where(row => row.PeriodDate >= from && row.PeriodDate <= to)
            .ExecuteDeleteAsync(cancellationToken);

        await _context.PnlDailyTaxBuckets
            .Where(row => row.PeriodDate >= from && row.PeriodDate <= to)
            .ExecuteDeleteAsync(cancellationToken);

        if (aggregates.Count > 0)
        {
            await _context.PnlDailyAggregates.AddRangeAsync(aggregates, cancellationToken);
        }

        if (taxBuckets.Count > 0)
        {
            await _context.PnlDailyTaxBuckets.AddRangeAsync(taxBuckets, cancellationToken);
        }

        await _context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<PnlAggregateRebuildRange>> LoadTenantsMissingAggregatesAsync(
        CancellationToken cancellationToken)
    {
        const string sql =
            """
            SELECT
                l."TenantId" AS "TenantId",
                MIN(COALESCE(l."SaleDate", l."FinancialPeriodFrom")) AS "From",
                MAX(COALESCE(l."SaleDate", l."FinancialPeriodFrom")) AS "To"
            FROM finance."PnlLines" AS l
            WHERE COALESCE(l."SaleDate", l."FinancialPeriodFrom") IS NOT NULL
                AND NOT EXISTS (
                    SELECT 1
                    FROM finance."PnlDailyAggregates" AS a
                    WHERE a."TenantId" = l."TenantId"
                )
            GROUP BY l."TenantId"
            """;

        return await _context.Database
            .SqlQueryRaw<PnlAggregateRebuildRange>(sql)
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<PnlDailyAggregate>> GetDailyAggregatesAsync(
        DateOnly from,
        DateOnly to,
        string currency,
        Guid? channelId,
        CancellationToken cancellationToken)
    {
        EnsureTenantContext();

        IQueryable<PnlDailyAggregate> query = _context.PnlDailyAggregates
            .AsNoTracking()
            .Where(row => row.PeriodDate >= from && row.PeriodDate <= to && row.Currency == currency);

        if (channelId.HasValue)
        {
            Guid channel = channelId.Value;
            query = query.Where(row => row.ChannelId == channel);
        }

        return await query
            .OrderBy(row => row.PeriodDate)
            .ThenBy(row => row.ChannelId)
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<PnlDailyTaxBucket>> GetDailyTaxBucketsAsync(
        DateOnly from,
        DateOnly to,
        string currency,
        Guid? channelId,
        CancellationToken cancellationToken)
    {
        EnsureTenantContext();

        IQueryable<PnlDailyTaxBucket> query = _context.PnlDailyTaxBuckets
            .AsNoTracking()
            .Where(row => row.PeriodDate >= from && row.PeriodDate <= to && row.Currency == currency);

        if (channelId.HasValue)
        {
            Guid channel = channelId.Value;
            query = query.Where(row => row.ChannelId == channel);
        }

        return await query
            .OrderBy(row => row.PeriodDate)
            .ThenBy(row => row.ChannelId)
            .ToListAsync(cancellationToken);
    }

    private void EnsureTenantContext()
    {
        if (_tenantContext.TenantId is null)
        {
            throw new InvalidOperationException("Cannot read P&L aggregates without a resolved tenant.");
        }
    }
}
