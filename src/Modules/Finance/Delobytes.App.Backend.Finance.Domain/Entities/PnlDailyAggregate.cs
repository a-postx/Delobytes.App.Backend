using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Finance.Domain.Enums;

namespace Delobytes.App.Backend.Finance.Domain.Entities;

/// <summary>
/// Daily P&amp;L totals folded from <see cref="PnlLine"/> rows, adjustments and the tax layer.
/// Read models roll these rows up to weeks and months without scanning the line table.
/// </summary>
public class PnlDailyAggregate : ITenantScoped
{
    public Guid Id { get; set; }

    /// <summary>Gets or sets the channel identifier, or <see cref="Guid.Empty"/> for a group without a channel.</summary>
    public Guid ChannelId { get; set; }

    public DateOnly PeriodDate { get; set; }

    public string Currency { get; set; } = default!;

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

    public decimal RevenueWithMarginAmount { get; set; }

    public decimal ProductionCostWithMarginAmount { get; set; }

    public decimal RevenueWithoutCostAmount { get; set; }

    public decimal NetRevenueWithMarginAmount { get; set; }

    public decimal NetRevenueWithoutCostAmount { get; set; }

    public decimal RevenueWithTaxAdjustedMarginAmount { get; set; }

    public decimal NetRevenueWithTaxAdjustedMarginAmount { get; set; }

    public decimal ProvisionalRevenueAmount { get; set; }

    public decimal OverdueRevenueAmount { get; set; }

    public decimal ClosedWithExceptionRevenueAmount { get; set; }

    public int QuantityOrdered { get; set; }

    public int QuantitySold { get; set; }

    public int LinesWithMargin { get; set; }

    public int LinesWithTaxAdjustedMargin { get; set; }

    public int OverdueLines { get; set; }

    public PnlLineCompleteness CompletenessState { get; set; } = PnlLineCompleteness.Complete;

    public DateTimeOffset UpdatedAt { get; set; }
}
