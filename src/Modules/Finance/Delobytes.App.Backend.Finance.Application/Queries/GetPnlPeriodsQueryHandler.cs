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

/// <summary>One period column of the P&amp;L matrix.</summary>
public sealed class PnlPeriodsColumnView
{
    public DateOnly PeriodStart { get; set; }

    public DateOnly PeriodEnd { get; set; }

    /// <summary>Gets or sets the first day of the period inside the requested range.</summary>
    public DateOnly IncludedFrom { get; set; }

    /// <summary>Gets or sets the last day of the period inside the requested range.</summary>
    public DateOnly IncludedTo { get; set; }

    public bool IsPartial { get; set; }
}

/// <summary>One cell of a matrix row: the signed amount and its share of the period revenue.</summary>
public sealed class PnlPeriodRowCellView
{
    public decimal? Amount { get; set; }

    public decimal? ShareOfRevenue { get; set; }
}

/// <summary>One P&amp;L line of the matrix with a cell per period and the total range cell.</summary>
public sealed class PnlPeriodMatrixRowView
{
    public string Key { get; set; } = default!;

    public PnlStatementRowKind Kind { get; set; }

    public List<PnlPeriodRowCellView> Cells { get; set; } = new();

    public PnlPeriodRowCellView Total { get; set; } = new();
}

/// <summary>One period point of the dynamics series.</summary>
public sealed class PnlPeriodSeriesPointView
{
    public DateOnly PeriodStart { get; set; }

    public DateOnly PeriodEnd { get; set; }

    public bool IsPartial { get; set; }

    public decimal? RevenueAmount { get; set; }

    public decimal? NetRevenueAmount { get; set; }

    public decimal? Margin { get; set; }

    public decimal ExpensesAmount { get; set; }

    public decimal? OperatingProfitAmount { get; set; }

    /// <summary>Gets or sets the positive estimated tax of the period.</summary>
    public decimal? TaxAmount { get; set; }

    public decimal? NetProfitAmount { get; set; }
}

/// <summary>Matrix of the management P&amp;L statement by weeks or months.</summary>
public sealed class PnlPeriodsResponse
{
    public DateOnly From { get; set; }

    public DateOnly To { get; set; }

    public string Currency { get; set; } = default!;

    public PnlPeriodGranularity Granularity { get; set; }

    public List<PnlPeriodsColumnView> Periods { get; set; } = new();

    public List<PnlPeriodMatrixRowView> Rows { get; set; } = new();

    public List<PnlPeriodSeriesPointView> Series { get; set; } = new();

    public int ExcludedByCurrency { get; set; }

    public List<PnlCurrencyExclusion> ExcludedCurrencies { get; set; } = new();
}

/// <summary>Request of the P&amp;L matrix by weeks or months.</summary>
public sealed class GetPnlPeriodsQuery : IRequest<PnlPeriodsResponse>
{
    public PnlQueryFilter Filter { get; set; } = new();

    public PnlPeriodGranularity Granularity { get; set; } = PnlPeriodGranularity.Month;
}

/// <summary>
/// Handles <see cref="GetPnlPeriodsQuery"/>. The matrix is folded from the precomputed daily
/// aggregates; recurring expenses are prorated into every period without intermediate rounding and
/// taxes are rebuilt from the daily tax buckets. The total column is computed over the whole
/// requested range rather than by adding rounded period cells.
/// </summary>
public sealed class GetPnlPeriodsQueryHandler : IRequestHandler<GetPnlPeriodsQuery, PnlPeriodsResponse>
{
    private static readonly (string Key, PnlStatementRowKind Kind)[] RowDefinitions =
    {
        ("revenue", PnlStatementRowKind.Group),
        ("deductions", PnlStatementRowKind.Detail),
        ("netRevenue", PnlStatementRowKind.Total),
        ("productionCost", PnlStatementRowKind.Detail),
        ("margin", PnlStatementRowKind.Total),
        ("opex", PnlStatementRowKind.Detail),
        ("operatingProfit", PnlStatementRowKind.Total),
        ("tax", PnlStatementRowKind.Detail),
        ("netProfit", PnlStatementRowKind.Result),
    };

    private readonly IPnlAggregateStore _aggregateStore;
    private readonly IPnlReadStore _readStore;
    private readonly IPnlExpenseStore _expenseStore;
    private readonly ITenantSettingsProvider _settingsProvider;

    /// <param name="aggregateStore">Daily aggregate store.</param>
    /// <param name="readStore">Live read store for product adjustments and currency exclusions.</param>
    /// <param name="expenseStore">Periodic expense store.</param>
    /// <param name="settingsProvider">Provider of the accounting currency.</param>
    public GetPnlPeriodsQueryHandler(
        IPnlAggregateStore aggregateStore,
        IPnlReadStore readStore,
        IPnlExpenseStore expenseStore,
        ITenantSettingsProvider settingsProvider)
    {
        _aggregateStore = aggregateStore;
        _readStore = readStore;
        _expenseStore = expenseStore;
        _settingsProvider = settingsProvider;
    }

    /// <inheritdoc/>
    public async Task<PnlPeriodsResponse> Handle(
        GetPnlPeriodsQuery request,
        CancellationToken cancellationToken)
    {
        TenantAccountingSettings settings =
            await _settingsProvider.GetAccountingSettingsAsync(cancellationToken);

        DateOnly from = request.Filter.From
            ?? throw new ArgumentException("Начало периода обязательно.", nameof(request));
        DateOnly to = request.Filter.To
            ?? throw new ArgumentException("Конец периода обязателен.", nameof(request));

        string currency = settings.Currency;
        PnlLineFilter filter = new()
        {
            ChannelId = request.Filter.ChannelId,
            From = from,
            To = to,
        };

        IReadOnlyList<PnlDailyAggregate> daily = await _aggregateStore.GetDailyAggregatesAsync(
            from,
            to,
            currency,
            filter.ChannelId,
            cancellationToken);
        IReadOnlyList<PnlDailyTaxBucket> taxRows = await _aggregateStore.GetDailyTaxBucketsAsync(
            from,
            to,
            currency,
            filter.ChannelId,
            cancellationToken);
        IReadOnlyList<PnlProductAdjustment> adjustments =
            await _readStore.GetProductAdjustmentsAsync(filter, cancellationToken);
        IReadOnlyList<PnlCurrencyExclusion> exclusions =
            await _readStore.GetCurrencyExclusionsAsync(currency, filter, cancellationToken);
        IReadOnlyList<PnlExpenseEntry> expenseEntries = await _expenseStore.LoadCurrentEntriesAsync(
            from,
            to,
            filter.ChannelId,
            currency,
            cancellationToken);
        IReadOnlyList<PnlExpenseCategory> categories = expenseEntries.Count > 0
            ? await _expenseStore.GetCategoriesAsync(ensureSystemDefaults: false, cancellationToken)
            : Array.Empty<PnlExpenseCategory>();
        Dictionary<Guid, PnlExpenseCategory> categoriesById = categories.ToDictionary(
            category => category.Id);

        PnlPeriodGranularity granularity = request.Granularity;
        List<DateOnly> bucketStarts = BuildBucketStarts(from, to, granularity);
        Dictionary<DateOnly, PnlSummaryGroupAggregate> lineAggregates = BuildLineAggregates(
            daily,
            granularity);
        Dictionary<DateOnly, List<PnlProductAdjustment>> adjustmentsByBucket =
            GroupAdjustmentsByBucket(adjustments, currency, granularity);
        Dictionary<DateOnly, List<PnlTaxBucket>> taxesByBucket = GroupTaxesByBucket(
            taxRows,
            granularity);

        List<PnlPeriodsColumnView> columns = new();
        List<PeriodData> periodData = new();

        foreach (DateOnly bucketStart in bucketStarts)
        {
            DateOnly bucketEnd = PnlPeriodBuckets.EndOf(bucketStart, granularity);
            DateOnly includedFrom = bucketStart < from ? from : bucketStart;
            DateOnly includedTo = bucketEnd > to ? to : bucketEnd;
            bool isPartial = includedFrom > bucketStart || includedTo < bucketEnd;

            PnlSummaryGroup group = BuildGroup(
                bucketStart,
                lineAggregates,
                adjustmentsByBucket);

            PnlSummaryRowView row = group.Build(
                PnlSummaryGroupBy.None,
                bucketStart,
                bucketEnd,
                isPartial);
            PnlExpensePeriodTotal expenses = PnlExpenseCalculator.Sum(
                expenseEntries,
                categoriesById,
                includedFrom,
                includedTo);
            IReadOnlyList<PnlTaxBucket> periodTaxBuckets =
                taxesByBucket.TryGetValue(bucketStart, out List<PnlTaxBucket>? bucketTaxes)
                    ? bucketTaxes
                    : Array.Empty<PnlTaxBucket>();
            PnlOverviewTaxesView taxes = GetPnlOverviewQueryHandler.BuildTaxes(row, periodTaxBuckets);

            columns.Add(new PnlPeriodsColumnView
            {
                PeriodStart = bucketStart,
                PeriodEnd = bucketEnd,
                IncludedFrom = includedFrom,
                IncludedTo = includedTo,
                IsPartial = isPartial,
            });
            periodData.Add(BuildPeriodData(row, expenses, taxes));
        }

        PeriodData totalData = BuildTotalData(
            from,
            to,
            lineAggregates,
            adjustmentsByBucket,
            expenseEntries,
            categoriesById,
            taxRows);

        List<PnlPeriodMatrixRowView> rows = BuildRows(periodData, totalData);
        List<PnlPeriodSeriesPointView> series = periodData
            .Select((period, index) => new PnlPeriodSeriesPointView
            {
                PeriodStart = columns[index].PeriodStart,
                PeriodEnd = columns[index].PeriodEnd,
                IsPartial = columns[index].IsPartial,
                RevenueAmount = period.Row.RevenueAmount,
                NetRevenueAmount = period.Row.NetRevenueAmount,
                Margin = period.Row.Margin,
                ExpensesAmount = period.Expenses.Amount,
                OperatingProfitAmount = period.OperatingProfitAmount,
                TaxAmount = period.Taxes.TotalTaxAmount,
                NetProfitAmount = period.NetProfitAmount,
            })
            .ToList();

        return new PnlPeriodsResponse
        {
            From = from,
            To = to,
            Currency = currency,
            Granularity = granularity,
            Periods = columns,
            Rows = rows,
            Series = series,
            ExcludedByCurrency = exclusions.Sum(exclusion => exclusion.Lines),
            ExcludedCurrencies = exclusions.ToList(),
        };
    }

    private static List<DateOnly> BuildBucketStarts(
        DateOnly from,
        DateOnly to,
        PnlPeriodGranularity granularity)
    {
        List<DateOnly> starts = new();
        DateOnly current = PnlPeriodBuckets.StartOf(from, granularity);
        DateOnly last = PnlPeriodBuckets.StartOf(to, granularity);

        while (true)
        {
            starts.Add(current);

            if (current == last)
            {
                break;
            }

            current = PnlPeriodBuckets.Next(current, granularity);
        }

        return starts;
    }

    private static Dictionary<DateOnly, PnlSummaryGroupAggregate> BuildLineAggregates(
        IReadOnlyList<PnlDailyAggregate> daily,
        PnlPeriodGranularity granularity)
    {
        Dictionary<DateOnly, PnlSummaryGroupAggregate> result = new();

        foreach (PnlDailyAggregate row in daily)
        {
            DateOnly bucket = PnlPeriodBuckets.StartOf(row.PeriodDate, granularity);

            if (!result.TryGetValue(bucket, out PnlSummaryGroupAggregate? aggregate))
            {
                aggregate = new PnlSummaryGroupAggregate { PeriodStart = bucket };
                result.Add(bucket, aggregate);
            }

            aggregate.Add(ToAggregate(row, bucket));
        }

        return result;
    }

    private static PnlSummaryGroupAggregate ToAggregate(PnlDailyAggregate row, DateOnly bucket)
    {
        return new PnlSummaryGroupAggregate
        {
            PeriodStart = bucket,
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
            CompletenessSeverity = CompletenessSeverity(row.CompletenessState),
            EarliestPeriodDate = row.PeriodDate,
            LatestPeriodDate = row.PeriodDate,
        };
    }

    private static int CompletenessSeverity(PnlLineCompleteness state)
    {
        return state switch
        {
            PnlLineCompleteness.Overdue => 3,
            PnlLineCompleteness.Provisional => 2,
            PnlLineCompleteness.ClosedWithException => 1,
            _ => 0,
        };
    }

    private static Dictionary<DateOnly, List<PnlProductAdjustment>> GroupAdjustmentsByBucket(
        IReadOnlyList<PnlProductAdjustment> adjustments,
        string currency,
        PnlPeriodGranularity granularity)
    {
        Dictionary<DateOnly, List<PnlProductAdjustment>> result = new();

        foreach (PnlProductAdjustment adjustment in adjustments)
        {
            if (!string.Equals(adjustment.Currency, currency, StringComparison.Ordinal))
            {
                continue;
            }

            DateOnly bucket = PnlPeriodBuckets.StartOf(adjustment.PeriodDate, granularity);

            if (!result.TryGetValue(bucket, out List<PnlProductAdjustment>? list))
            {
                list = new List<PnlProductAdjustment>();
                result.Add(bucket, list);
            }

            list.Add(adjustment);
        }

        return result;
    }

    private static Dictionary<DateOnly, List<PnlTaxBucket>> GroupTaxesByBucket(
        IReadOnlyList<PnlDailyTaxBucket> taxRows,
        PnlPeriodGranularity granularity)
    {
        Dictionary<DateOnly, List<PnlTaxBucket>> result = new();

        foreach (PnlDailyTaxBucket row in taxRows)
        {
            DateOnly bucket = PnlPeriodBuckets.StartOf(row.PeriodDate, granularity);

            if (!result.TryGetValue(bucket, out List<PnlTaxBucket>? list))
            {
                list = new List<PnlTaxBucket>();
                result.Add(bucket, list);
            }

            list.Add(new PnlTaxBucket
            {
                UsnRatePercent = row.UsnRatePercent,
                VatRatePercent = row.VatRatePercent,
                Lines = row.Lines,
                RevenueAmount = row.RevenueAmount,
                UsnAmount = row.UsnAmount,
                VatAmount = row.VatAmount,
            });
        }

        return result;
    }

    private static PnlSummaryGroup BuildGroup(
        DateOnly bucketStart,
        IReadOnlyDictionary<DateOnly, PnlSummaryGroupAggregate> lineAggregates,
        IReadOnlyDictionary<DateOnly, List<PnlProductAdjustment>> adjustmentsByBucket)
    {
        bool hasLines = lineAggregates.TryGetValue(bucketStart, out PnlSummaryGroupAggregate? aggregate);
        bool hasAdjustments = adjustmentsByBucket.TryGetValue(
            bucketStart,
            out List<PnlProductAdjustment>? adjustments);

        PnlSummaryGroup group;

        if (hasLines)
        {
            group = new PnlSummaryGroup(null, bucketStart);
            group.ApplyAggregate(aggregate!);
        }
        else if (hasAdjustments)
        {
            group = new PnlSummaryGroup(null, bucketStart);
        }
        else
        {
            return PnlSummaryGroup.EmptyPeriod(null, bucketStart);
        }

        if (hasAdjustments)
        {
            foreach (PnlProductAdjustment adjustment in adjustments!)
            {
                group.AddAdjustment(adjustment);
            }
        }

        return group;
    }

    private static PeriodData BuildTotalData(
        DateOnly from,
        DateOnly to,
        IReadOnlyDictionary<DateOnly, PnlSummaryGroupAggregate> lineAggregates,
        IReadOnlyDictionary<DateOnly, List<PnlProductAdjustment>> adjustmentsByBucket,
        IReadOnlyList<PnlExpenseEntry> expenseEntries,
        IReadOnlyDictionary<Guid, PnlExpenseCategory> categoriesById,
        IReadOnlyList<PnlDailyTaxBucket> taxRows)
    {
        PnlSummaryGroup group;

        if (lineAggregates.Count > 0)
        {
            PnlSummaryGroupAggregate totalAggregate = new() { PeriodStart = from };

            foreach (PnlSummaryGroupAggregate aggregate in lineAggregates.Values)
            {
                totalAggregate.Add(aggregate);
            }

            group = new PnlSummaryGroup(null, from);
            group.ApplyAggregate(totalAggregate);
        }
        else if (adjustmentsByBucket.Count > 0)
        {
            group = new PnlSummaryGroup(null, from);
        }
        else
        {
            group = PnlSummaryGroup.EmptyPeriod(null, from);
        }

        foreach (List<PnlProductAdjustment> adjustments in adjustmentsByBucket.Values)
        {
            foreach (PnlProductAdjustment adjustment in adjustments)
            {
                group.AddAdjustment(adjustment);
            }
        }

        PnlSummaryRowView row = group.Build(PnlSummaryGroupBy.None, from, to, isPartial: false);
        PnlExpensePeriodTotal expenses = PnlExpenseCalculator.Sum(
            expenseEntries,
            categoriesById,
            from,
            to);
        List<PnlTaxBucket> totalTaxBuckets = taxRows
            .Select(row => new PnlTaxBucket
            {
                UsnRatePercent = row.UsnRatePercent,
                VatRatePercent = row.VatRatePercent,
                Lines = row.Lines,
                RevenueAmount = row.RevenueAmount,
                UsnAmount = row.UsnAmount,
                VatAmount = row.VatAmount,
            })
            .ToList();
        PnlOverviewTaxesView taxes = GetPnlOverviewQueryHandler.BuildTaxes(row, totalTaxBuckets);

        return BuildPeriodData(row, expenses, taxes);
    }

    private static PeriodData BuildPeriodData(
        PnlSummaryRowView row,
        PnlExpensePeriodTotal expenses,
        PnlOverviewTaxesView taxes)
    {
        decimal? operatingProfit = row.Margin.HasValue
            ? Math.Round(row.Margin.Value - expenses.Amount, 2, MidpointRounding.AwayFromZero)
            : null;
        decimal? netProfit = operatingProfit.HasValue
            && taxes.HasTaxProfile
            && taxes.TotalTaxAmount.HasValue
                ? Math.Round(
                    operatingProfit.Value - taxes.TotalTaxAmount.Value,
                    2,
                    MidpointRounding.AwayFromZero)
                : null;

        return new PeriodData(row, expenses, taxes, operatingProfit, netProfit);
    }

    private static List<PnlPeriodMatrixRowView> BuildRows(
        IReadOnlyList<PeriodData> periods,
        PeriodData total)
    {
        List<PnlPeriodMatrixRowView> rows = new(periods.Count);

        foreach ((string key, PnlStatementRowKind kind) in RowDefinitions)
        {
            PnlPeriodMatrixRowView row = new()
            {
                Key = key,
                Kind = kind,
                Total = BuildCell(key, total),
            };

            foreach (PeriodData period in periods)
            {
                row.Cells.Add(BuildCell(key, period));
            }

            rows.Add(row);
        }

        return rows;
    }

    private static PnlPeriodRowCellView BuildCell(string key, PeriodData period)
    {
        decimal? amount = AmountOf(key, period);
        decimal? share = amount.HasValue && period.Row.RevenueAmount is > 0m
            ? Math.Round(
                amount.Value / period.Row.RevenueAmount.Value * 100m,
                1,
                MidpointRounding.AwayFromZero)
            : null;

        return new PnlPeriodRowCellView
        {
            Amount = amount,
            ShareOfRevenue = share,
        };
    }

    private static decimal? AmountOf(string key, PeriodData period)
    {
        return key switch
        {
            "revenue" => period.Row.RevenueAmount,
            "deductions" => Subtract(period.Row.NetRevenueAmount, period.Row.RevenueAmount),
            "netRevenue" => period.Row.NetRevenueAmount,
            "productionCost" => Negate(period.Row.ProductionCostAmount),
            "margin" => period.Row.Margin,
            "opex" => -period.Expenses.Amount,
            "operatingProfit" => period.OperatingProfitAmount,
            "tax" => Negate(period.Taxes.TotalTaxAmount),
            "netProfit" => period.NetProfitAmount,
            _ => throw new ArgumentOutOfRangeException(nameof(key), key, "Unknown statement row key."),
        };
    }

    private static decimal? Subtract(decimal? left, decimal? right)
    {
        return left.HasValue && right.HasValue ? left.Value - right.Value : null;
    }

    private static decimal? Negate(decimal? value)
    {
        return value.HasValue ? -value.Value : null;
    }

    private sealed record PeriodData(
        PnlSummaryRowView Row,
        PnlExpensePeriodTotal Expenses,
        PnlOverviewTaxesView Taxes,
        decimal? OperatingProfitAmount,
        decimal? NetProfitAmount);
}
