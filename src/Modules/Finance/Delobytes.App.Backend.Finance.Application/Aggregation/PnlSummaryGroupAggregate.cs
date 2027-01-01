using Delobytes.App.Backend.Finance.Application.Queries;

namespace Delobytes.App.Backend.Finance.Application.Aggregation;

/// <summary>
/// One folded group as the database aggregation returns it. Every nullable sum keeps the null of an
/// unknown money value, so applying it to <see cref="PnlSummaryGroup"/> is the same fold the line
/// stream performed, only done in SQL. The aggregate can be added to another one to roll a
/// composite group (bucket x channel x product) up to every requested axis without a second query.
/// </summary>
public sealed class PnlSummaryGroupAggregate
{
    public DateOnly PeriodStart { get; set; }

    public Guid? ChannelId { get; set; }

    public Guid? ProductId { get; set; }

    public int Lines { get; set; }

    public decimal? RevenueAmount { get; set; }

    public decimal? CommissionAmount { get; set; }

    public decimal? AcquiringAmount { get; set; }

    public decimal? DeliveryFeeAmount { get; set; }

    public decimal? RefundAmount { get; set; }

    public decimal? CompensationAmount { get; set; }

    public decimal? PenaltyAmount { get; set; }

    public decimal? NetRevenueAmount { get; set; }

    public decimal? ProductionCostAmount { get; set; }

    public decimal? EstimatedTax { get; set; }

    public decimal? Margin { get; set; }

    public decimal? MarginFromSalesAmount { get; set; }

    public decimal? MarginWithoutSaleAmount { get; set; }

    public decimal? TaxAdjustedMargin { get; set; }

    public decimal? ControlDifferenceAmount { get; set; }

    public int QuantityOrdered { get; set; }

    public int QuantitySold { get; set; }

    public int LinesWithMargin { get; set; }

    public int LinesWithTaxAdjustedMargin { get; set; }

    public decimal RevenueWithMarginAmount { get; set; }

    public decimal ProductionCostWithMarginAmount { get; set; }

    public decimal NetRevenueWithMarginAmount { get; set; }

    public decimal RevenueWithoutCostAmount { get; set; }

    public decimal NetRevenueWithoutCostAmount { get; set; }

    public decimal RevenueWithTaxAdjustedMarginAmount { get; set; }

    public decimal NetRevenueWithTaxAdjustedMarginAmount { get; set; }

    public decimal ProvisionalRevenueAmount { get; set; }

    public int OverdueLines { get; set; }

    public decimal OverdueRevenueAmount { get; set; }

    public decimal ClosedWithExceptionRevenueAmount { get; set; }

    public int CompletenessSeverity { get; set; }

    public DateOnly? EarliestPeriodDate { get; set; }

    public DateOnly? LatestPeriodDate { get; set; }

    /// <summary>
    /// Adds another aggregate of the same granularity to this one. The sums stay null-preserving:
    /// a side that reported no money of a component does not turn an unknown total into zero.
    /// </summary>
    public void Add(PnlSummaryGroupAggregate other)
    {
        ArgumentNullException.ThrowIfNull(other);

        Lines += other.Lines;
        RevenueAmount = Accumulate(RevenueAmount, other.RevenueAmount);
        CommissionAmount = Accumulate(CommissionAmount, other.CommissionAmount);
        AcquiringAmount = Accumulate(AcquiringAmount, other.AcquiringAmount);
        DeliveryFeeAmount = Accumulate(DeliveryFeeAmount, other.DeliveryFeeAmount);
        RefundAmount = Accumulate(RefundAmount, other.RefundAmount);
        CompensationAmount = Accumulate(CompensationAmount, other.CompensationAmount);
        PenaltyAmount = Accumulate(PenaltyAmount, other.PenaltyAmount);
        NetRevenueAmount = Accumulate(NetRevenueAmount, other.NetRevenueAmount);
        ProductionCostAmount = Accumulate(ProductionCostAmount, other.ProductionCostAmount);
        EstimatedTax = Accumulate(EstimatedTax, other.EstimatedTax);
        Margin = Accumulate(Margin, other.Margin);
        MarginFromSalesAmount = Accumulate(MarginFromSalesAmount, other.MarginFromSalesAmount);
        MarginWithoutSaleAmount = Accumulate(MarginWithoutSaleAmount, other.MarginWithoutSaleAmount);
        TaxAdjustedMargin = Accumulate(TaxAdjustedMargin, other.TaxAdjustedMargin);
        ControlDifferenceAmount = Accumulate(ControlDifferenceAmount, other.ControlDifferenceAmount);
        QuantityOrdered += other.QuantityOrdered;
        QuantitySold += other.QuantitySold;
        LinesWithMargin += other.LinesWithMargin;
        LinesWithTaxAdjustedMargin += other.LinesWithTaxAdjustedMargin;
        RevenueWithMarginAmount += other.RevenueWithMarginAmount;
        ProductionCostWithMarginAmount += other.ProductionCostWithMarginAmount;
        NetRevenueWithMarginAmount += other.NetRevenueWithMarginAmount;
        RevenueWithoutCostAmount += other.RevenueWithoutCostAmount;
        NetRevenueWithoutCostAmount += other.NetRevenueWithoutCostAmount;
        RevenueWithTaxAdjustedMarginAmount += other.RevenueWithTaxAdjustedMarginAmount;
        NetRevenueWithTaxAdjustedMarginAmount += other.NetRevenueWithTaxAdjustedMarginAmount;
        ProvisionalRevenueAmount += other.ProvisionalRevenueAmount;
        OverdueLines += other.OverdueLines;
        OverdueRevenueAmount += other.OverdueRevenueAmount;
        ClosedWithExceptionRevenueAmount += other.ClosedWithExceptionRevenueAmount;

        if (other.CompletenessSeverity > CompletenessSeverity)
        {
            CompletenessSeverity = other.CompletenessSeverity;
        }

        if (other.EarliestPeriodDate.HasValue
            && (!EarliestPeriodDate.HasValue || other.EarliestPeriodDate < EarliestPeriodDate))
        {
            EarliestPeriodDate = other.EarliestPeriodDate;
        }

        if (other.LatestPeriodDate.HasValue
            && (!LatestPeriodDate.HasValue || other.LatestPeriodDate > LatestPeriodDate))
        {
            LatestPeriodDate = other.LatestPeriodDate;
        }
    }

    private static decimal? Accumulate(decimal? accumulator, decimal? value)
    {
        if (!value.HasValue)
        {
            return accumulator;
        }

        return accumulator.HasValue ? accumulator.Value + value.Value : value.Value;
    }
}
