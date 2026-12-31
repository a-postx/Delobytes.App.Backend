namespace Delobytes.App.Backend.Finance.Application.ReadModels;

/// <summary>
/// A product-level adjustment derived from journal entries that name a product but match no
/// order line: a channel fine for a product whose order has not arrived, for example. It carries
/// money of the period without pretending to be a P&amp;L line of a sale.
/// </summary>
public sealed class PnlProductAdjustment
{
    public Guid ChannelId { get; set; }

    public Guid? ProductId { get; set; }

    public Guid? ChannelProductId { get; set; }

    public string ExternalProductId { get; set; } = default!;

    public string Currency { get; set; } = default!;

    /// <summary>
    /// Gets or sets the date the adjustment belongs to. A fine is reported on the day its document
    /// was issued, so this is also the period date.
    /// </summary>
    public DateOnly PeriodDate { get; set; }

    /// <summary>
    /// Gets or sets the signed penalty amount: negative when the channel withheld money from the
    /// seller, positive for a reversal.
    /// </summary>
    public decimal PenaltyAmount { get; set; }
}
