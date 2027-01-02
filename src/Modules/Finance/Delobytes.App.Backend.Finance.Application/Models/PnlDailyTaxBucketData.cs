namespace Delobytes.App.Backend.Finance.Application.Models;

/// <summary>
/// Daily tax sums of one channel and one rate pair before any rounding.
/// </summary>
public sealed class PnlDailyTaxBucketData
{
    public DateOnly PeriodDate { get; set; }

    public Guid? ChannelId { get; set; }

    public string Currency { get; set; } = default!;

    public decimal UsnRatePercent { get; set; }

    public decimal VatRatePercent { get; set; }

    public int Lines { get; set; }

    public decimal RevenueAmount { get; set; }

    public decimal VatAmount { get; set; }

    public decimal UsnAmount { get; set; }
}
