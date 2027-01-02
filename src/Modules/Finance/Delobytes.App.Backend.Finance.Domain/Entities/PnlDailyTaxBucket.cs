using Delobytes.App.Backend.Contracts.Interfaces;

namespace Delobytes.App.Backend.Finance.Domain.Entities;

/// <summary>
/// Daily tax sums split by the tax profile that applies to the sale date. Amounts stay unrounded so
/// a later rollup can round them once, like the live tax calculation does.
/// </summary>
public class PnlDailyTaxBucket : ITenantScoped
{
    public Guid Id { get; set; }

    /// <summary>Gets or sets the channel identifier, or <see cref="Guid.Empty"/> for a group without a channel.</summary>
    public Guid ChannelId { get; set; }

    /// <summary>Gets or sets the day the sale dates of the bucket fall on.</summary>
    public DateOnly PeriodDate { get; set; }

    public string Currency { get; set; } = default!;

    public decimal UsnRatePercent { get; set; }

    public decimal VatRatePercent { get; set; }

    public int Lines { get; set; }

    public decimal RevenueAmount { get; set; }

    public decimal VatAmount { get; set; }

    public decimal UsnAmount { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
