namespace Delobytes.App.Backend.Finance.Application.Queries;

/// <summary>Visual role of a statement row.</summary>
public enum PnlStatementRowKind
{
    /// <summary>A section heading that owns collapsible detail rows.</summary>
    Group = 0,

    /// <summary>A detail or single row without a subtotal background.</summary>
    Detail = 1,

    /// <summary>A subtotal or total row.</summary>
    Total = 2,

    /// <summary>The bottom line of the statement.</summary>
    Result = 3,
}

/// <summary>One row of the management P&amp;L statement with its share and comparison.</summary>
public sealed class PnlStatementRowView
{
    public string Key { get; set; } = default!;

    public PnlStatementRowKind Kind { get; set; }

    /// <summary>Gets or sets the key of the group row this detail row belongs to, or null for top-level rows.</summary>
    public string? ParentKey { get; set; }

    /// <summary>Gets or sets the category name of a periodic expense row; null for fixed rows.</summary>
    public string? Name { get; set; }

    /// <summary>Gets or sets the amount as the statement displays it: expenses are negative.</summary>
    public decimal? Amount { get; set; }

    /// <summary>Gets or sets the share of the period gross revenue in percent.</summary>
    public decimal? ShareOfRevenue { get; set; }

    public decimal? PreviousAmount { get; set; }

    public decimal? DeltaAmount { get; set; }

    public decimal? DeltaPercent { get; set; }
}

/// <summary>The canonical management P&amp;L statement of one period.</summary>
public sealed class PnlStatementView
{
    public List<PnlStatementRowView> Rows { get; set; } = new();
}

/// <summary>
/// Builds the ordered statement rows from the folded overview: the frontend prints the rows as they
/// come and never decides their order, sign or which of them are totals.
/// </summary>
internal static class PnlStatementBuilder
{
    public static PnlStatementView? Build(
        PnlSummaryRowView? totals,
        PnlSummaryRowView? previous,
        PnlOverviewTaxesView taxes,
        PnlOverviewTaxesView previousTaxes,
        PnlOverviewPeriodExpensesView? periodExpenses,
        PnlOverviewNetProfitView? netProfit)
    {
        if (totals is null)
        {
            return null;
        }

        decimal? revenue = totals.RevenueAmount;
        List<PnlStatementRowView> rows = new();

        rows.Add(Row("revenue", PnlStatementRowKind.Group, totals.RevenueAmount, previous?.RevenueAmount, revenue));
        AddDetail(rows, "compensation", "revenue", totals.CompensationAmount, previous?.CompensationAmount, revenue);
        AddDetail(rows, "commission", "revenue", totals.CommissionAmount, previous?.CommissionAmount, revenue);
        AddDetail(rows, "acquiring", "revenue", totals.AcquiringAmount, previous?.AcquiringAmount, revenue);
        AddDetail(rows, "deliveryFee", "revenue", totals.DeliveryFeeAmount, previous?.DeliveryFeeAmount, revenue);
        AddDetail(rows, "refund", "revenue", totals.RefundAmount, previous?.RefundAmount, revenue);
        AddDetail(rows, "penalty", "revenue", totals.PenaltyAmount, previous?.PenaltyAmount, revenue);
        rows.Add(Row("netRevenue", PnlStatementRowKind.Total, totals.NetRevenueAmount, previous?.NetRevenueAmount, revenue));
        rows.Add(Row(
            "productionCost",
            PnlStatementRowKind.Detail,
            Negate(totals.ProductionCostAmount),
            Negate(previous?.ProductionCostAmount),
            revenue));
        rows.Add(Row("margin", PnlStatementRowKind.Total, totals.Margin, previous?.Margin, revenue));

        decimal? opexAmount = periodExpenses is null ? null : -periodExpenses.TotalAmount;
        decimal? previousOpexAmount = periodExpenses?.PreviousTotalAmount is decimal previousExpenseTotal
            ? -previousExpenseTotal
            : null;
        rows.Add(Row("opex", PnlStatementRowKind.Group, opexAmount, previousOpexAmount, revenue));

        if (periodExpenses is not null)
        {
            foreach (PnlOverviewExpenseCategoryView category in periodExpenses.Categories)
            {
                decimal? previousCategoryAmount = category.PreviousAmount is decimal previousCategory
                    ? -previousCategory
                    : null;
                rows.Add(Row(
                    "opex:" + category.CategoryId.ToString("N"),
                    PnlStatementRowKind.Detail,
                    -category.Amount,
                    previousCategoryAmount,
                    revenue,
                    parentKey: "opex",
                    name: category.Name));
            }
        }

        rows.Add(Row(
            "operatingProfit",
            PnlStatementRowKind.Total,
            periodExpenses?.OperatingProfitAmount,
            periodExpenses?.PreviousOperatingProfitAmount,
            revenue));

        decimal? taxAmount = Negate(taxes.TotalTaxAmount);
        decimal? previousTaxAmount = Negate(previousTaxes.TotalTaxAmount);
        rows.Add(Row("tax", PnlStatementRowKind.Detail, taxAmount, previousTaxAmount, revenue));

        decimal? previousNetProfit = periodExpenses?.PreviousOperatingProfitAmount is decimal previousOperatingProfit
            && previousTaxes.TotalTaxAmount is decimal previousTax
            ? Math.Round(previousOperatingProfit - previousTax, 2, MidpointRounding.AwayFromZero)
            : null;
        rows.Add(Row("netProfit", PnlStatementRowKind.Result, netProfit?.Amount, previousNetProfit, revenue));

        return new PnlStatementView { Rows = rows };
    }

    private static void AddDetail(
        List<PnlStatementRowView> rows,
        string key,
        string parentKey,
        decimal? amount,
        decimal? previousAmount,
        decimal? revenue)
    {
        // Not reported is not zero: a component neither period reported stays out of the statement.
        if (!amount.HasValue && !previousAmount.HasValue)
        {
            return;
        }

        rows.Add(Row(key, PnlStatementRowKind.Detail, amount, previousAmount, revenue, parentKey: parentKey));
    }

    private static PnlStatementRowView Row(
        string key,
        PnlStatementRowKind kind,
        decimal? amount,
        decimal? previousAmount,
        decimal? revenue,
        string? parentKey = null,
        string? name = null)
    {
        decimal? deltaAmount = amount.HasValue && previousAmount.HasValue
            ? amount.Value - previousAmount.Value
            : null;
        decimal? deltaPercent = deltaAmount.HasValue && previousAmount.HasValue && previousAmount.Value != 0m
            ? Math.Round(deltaAmount.Value / Math.Abs(previousAmount.Value) * 100m, 1, MidpointRounding.AwayFromZero)
            : null;
        decimal? shareOfRevenue = amount.HasValue && revenue is > 0m
            ? Math.Round(amount.Value / revenue.Value * 100m, 1, MidpointRounding.AwayFromZero)
            : null;

        return new PnlStatementRowView
        {
            Key = key,
            Kind = kind,
            ParentKey = parentKey,
            Name = name,
            Amount = amount,
            ShareOfRevenue = shareOfRevenue,
            PreviousAmount = previousAmount,
            DeltaAmount = deltaAmount,
            DeltaPercent = deltaPercent,
        };
    }

    private static decimal? Negate(decimal? value)
    {
        return value.HasValue ? -value.Value : null;
    }
}
