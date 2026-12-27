namespace Delobytes.App.Backend.Billing.Domain.Entities;

/// <summary>
/// A B2B invoice for one plan billing period, including the buyer and seller snapshots used to
/// render the invoice and act.
/// </summary>
public class Invoice
{
    public Guid Id { get; set; }

    public Guid TenantId { get; set; }

    public Guid PlanId { get; set; }

    public string Number { get; set; } = default!;

    public string Status { get; set; } = default!;

    public string PlanCode { get; set; } = default!;

    public string PlanName { get; set; } = default!;

    public int PeriodMonths { get; set; }

    /// <summary>
    /// Gets or sets the plan price for one billing period in rubles.
    /// </summary>
    public decimal UnitPrice { get; set; }

    /// <summary>
    /// Gets or sets the invoice total in rubles.
    /// </summary>
    public decimal Amount { get; set; }

    public decimal VatRatePercent { get; set; }

    /// <summary>
    /// Gets or sets the VAT amount included in <see cref="Amount"/> in rubles.
    /// </summary>
    public decimal VatAmount { get; set; }

    public string Currency { get; set; } = "RUB";

    public string BuyerSnapshotJson { get; set; } = default!;

    public string SellerSnapshotJson { get; set; } = default!;

    public DateTimeOffset IssuedAt { get; set; }

    public DateTimeOffset DueAt { get; set; }

    public DateTimeOffset? PaidAt { get; set; }

    public DateTimeOffset? CanceledAt { get; set; }

    public string? Actor { get; set; }

    public string? Comment { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public Plan Plan { get; set; } = default!;
}
