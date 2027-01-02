namespace Delobytes.App.Backend.Finance.Application.Queries;

/// <summary>
/// Grouping of the P&amp;L tax buckets.
/// </summary>
public enum PnlTaxBucketGrouping
{
    /// <summary>One bucket per tax profile rate pair over the whole filtered range.</summary>
    TaxProfile = 0,

    /// <summary>
    /// One bucket per sale date, channel, currency and tax profile rate pair. Currency is not a
    /// filter in this mode: every currency is grouped separately.
    /// </summary>
    DailyChannelCurrency = 1,
}
