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

/// <summary>Effect of the row change on profit, used to colour the variance columns.</summary>
public enum PnlStatementRowEffect
{
    Neutral = 0,
    Favourable = 1,
    Unfavourable = 2,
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

    /// <summary>
    /// Gets or sets the change of the row magnitude: expenses are compared by their magnitude, so
    /// a growing expense reports a positive delta and a shrinking one a negative delta.
    /// </summary>
    public decimal? DeltaAmount { get; set; }

    public decimal? DeltaPercent { get; set; }

    /// <summary>Gets or sets whether the change improved or worsened profit.</summary>
    public PnlStatementRowEffect Effect { get; set; }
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
        PnlOverviewNetProfitView? netProfit,
        bool comparisonComparable = true)
    {
        if (totals is null)
        {
            return null;
        }

        decimal? revenue = totals.RevenueAmount;
        List<PnlStatementRowView> rows = new();

        rows.Add(Row("revenue", PnlStatementRowKind.Group, totals.RevenueAmount, previous?.RevenueAmount, revenue, isExpense: false));
        AddDetail(rows, "compensation", "revenue", totals.CompensationAmount, previous?.CompensationAmount, revenue, isExpense: false);
        AddDetail(rows, "commission", "revenue", totals.CommissionAmount, previous?.CommissionAmount, revenue, isExpense: true);
        AddDetail(rows, "acquiring", "revenue", totals.AcquiringAmount, previous?.AcquiringAmount, revenue, isExpense: true);
        AddDetail(rows, "deliveryFee", "revenue", totals.DeliveryFeeAmount, previous?.DeliveryFeeAmount, revenue, isExpense: true);
        AddDetail(rows, "refund", "revenue", totals.RefundAmount, previous?.RefundAmount, revenue, isExpense: true);
        AddDetail(rows, "penalty", "revenue", totals.PenaltyAmount, previous?.PenaltyAmount, revenue, isExpense: true);
        rows.Add(Row("netRevenue", PnlStatementRowKind.Total, totals.NetRevenueAmount, previous?.NetRevenueAmount, revenue, isExpense: false));
        rows.Add(Row(
            "productionCost",
            PnlStatementRowKind.Detail,
            Negate(totals.ProductionCostAmount),
            Negate(previous?.ProductionCostAmount),
            revenue,
            isExpense: true));
        rows.Add(Row("margin", PnlStatementRowKind.Total, totals.Margin, previous?.Margin, revenue, isExpense: false));

        decimal? opexAmount = periodExpenses is null ? null : -periodExpenses.TotalAmount;
        decimal? previousOpexAmount = periodExpenses?.PreviousTotalAmount is decimal previousExpenseTotal
            ? -previousExpenseTotal
            : null;
        rows.Add(Row("opex", PnlStatementRowKind.Group, opexAmount, previousOpexAmount, revenue, isExpense: true));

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
                    isExpense: true,
                    parentKey: "opex",
                    name: category.Name));
            }
        }

        rows.Add(Row(
            "operatingProfit",
            PnlStatementRowKind.Total,
            periodExpenses?.OperatingProfitAmount,
            periodExpenses?.PreviousOperatingProfitAmount,
            revenue,
            isExpense: false));

        decimal? taxAmount = Negate(taxes.TotalTaxAmount);
        decimal? previousTaxAmount = Negate(previousTaxes.TotalTaxAmount);
        rows.Add(Row("tax", PnlStatementRowKind.Detail, taxAmount, previousTaxAmount, revenue, isExpense: true));

        decimal? previousNetProfit = periodExpenses?.PreviousOperatingProfitAmount is decimal previousOperatingProfit
            && previousTaxes.TotalTaxAmount is decimal previousTax
            ? Math.Round(previousOperatingProfit - previousTax, 2, MidpointRounding.AwayFromZero)
            : null;
        rows.Add(Row("netProfit", PnlStatementRowKind.Result, netProfit?.Amount, previousNetProfit, revenue, isExpense: false));

        if (!comparisonComparable)
        {
            // A delta of an incomplete period would compare different populations, so the change is
            // withheld while the period is not fully covered by the channel reports.
            foreach (PnlStatementRowView row in rows)
            {
                row.DeltaAmount = null;
                row.DeltaPercent = null;
                row.Effect = PnlStatementRowEffect.Neutral;
            }
        }

        return new PnlStatementView { Rows = rows };
    }

    private static void AddDetail(
        List<PnlStatementRowView> rows,
        string key,
        string parentKey,
        decimal? amount,
        decimal? previousAmount,
        decimal? revenue,
        bool isExpense)
    {
        // Not reported is not zero: a component neither period reported stays out of the statement.
        if (!amount.HasValue && !previousAmount.HasValue)
        {
            return;
        }

        rows.Add(Row(
            key,
            PnlStatementRowKind.Detail,
            amount,
            previousAmount,
            revenue,
            isExpense,
            parentKey: parentKey));
    }

    private static PnlStatementRowView Row(
        string key,
        PnlStatementRowKind kind,
        decimal? amount,
        decimal? previousAmount,
        decimal? revenue,
        bool isExpense,
        string? parentKey = null,
        string? name = null)
    {
        decimal? deltaAmount = null;

        if (amount.HasValue && previousAmount.HasValue)
        {
            // Expenses are displayed as negative amounts, so their magnitude moves the other way:
            // a growing expense reports a positive delta and a shrinking one a negative delta.
            deltaAmount = isExpense
                ? previousAmount.Value - amount.Value
                : amount.Value - previousAmount.Value;
        }

        decimal? deltaPercent = deltaAmount.HasValue && previousAmount.HasValue && previousAmount.Value != 0m
            ? Math.Round(deltaAmount.Value / Math.Abs(previousAmount.Value) * 100m, 1, MidpointRounding.AwayFromZero)
            : null;
        decimal? shareOfRevenue = amount.HasValue && revenue is > 0m
            ? Math.Round(amount.Value / revenue.Value * 100m, 1, MidpointRounding.AwayFromZero)
            : null;

        PnlStatementRowEffect effect = PnlStatementRowEffect.Neutral;

        if (deltaAmount.HasValue && deltaAmount.Value != 0m)
        {
            bool favourable = isExpense ? deltaAmount.Value < 0m : deltaAmount.Value > 0m;
            effect = favourable ? PnlStatementRowEffect.Favourable : PnlStatementRowEffect.Unfavourable;
        }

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
            Effect = effect,
        };
    }

    private static decimal? Negate(decimal? value)
    {
        return value.HasValue ? -value.Value : null;
    }
}
