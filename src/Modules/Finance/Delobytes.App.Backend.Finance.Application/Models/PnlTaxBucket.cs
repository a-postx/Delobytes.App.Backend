namespace Delobytes.App.Backend.Finance.Application.Models;

/// <summary>
/// Tax amounts of the lines that share one tax profile: the rate pair and the sums the profile
/// produced over the period.
/// </summary>
public sealed class PnlTaxBucket
{
    /// <summary>Gets or sets the sale date; populated only when grouped by day.</summary>
    public DateOnly? PeriodDate { get; set; }

    /// <summary>Gets or sets the channel; populated only when grouped by day, channel and currency.</summary>
    public Guid? ChannelId { get; set; }

    /// <summary>Gets or sets the currency; populated only when grouped by day, channel and currency.</summary>
    public string? Currency { get; set; }

    public decimal UsnRatePercent { get; set; }

    public decimal VatRatePercent { get; set; }

    /// <summary>Gets or sets the number of sale lines the profile covers.</summary>
    public int Lines { get; set; }

    /// <summary>Gets or sets the gross revenue of the covered lines.</summary>
    public decimal RevenueAmount { get; set; }

    /// <summary>Gets or sets the USN charged on the revenue without VAT.</summary>
    public decimal UsnAmount { get; set; }

    /// <summary>Gets or sets the VAT contained in the gross revenue.</summary>
    public decimal VatAmount { get; set; }
}
