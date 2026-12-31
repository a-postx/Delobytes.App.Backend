namespace Delobytes.App.Backend.Finance.Application.ReadModels;

/// <summary>
/// Merges the currency exclusions of P&amp;L lines with the exclusions of product adjustments, so
/// a single-currency report accounts for all money its filter kept out.
/// </summary>
public static class PnlProductAdjustmentExclusions
{
    public static List<PnlCurrencyExclusion> Merge(
        IEnumerable<PnlCurrencyExclusion> lineExclusions,
        IReadOnlyList<PnlProductAdjustment> adjustments,
        string currency)
    {
        List<PnlCurrencyExclusion> result = lineExclusions
            .Select(exclusion => new PnlCurrencyExclusion
            {
                Currency = exclusion.Currency,
                Lines = exclusion.Lines,
                RevenueAmount = exclusion.RevenueAmount,
                Adjustments = exclusion.Adjustments,
                AdjustmentAmount = exclusion.AdjustmentAmount,
            })
            .ToList();

        IEnumerable<IGrouping<string, PnlProductAdjustment>> foreignAdjustments = adjustments
            .Where(adjustment => !string.Equals(adjustment.Currency, currency, StringComparison.Ordinal))
            .GroupBy(adjustment => adjustment.Currency, StringComparer.Ordinal);

        foreach (IGrouping<string, PnlProductAdjustment> group in foreignAdjustments)
        {
            PnlCurrencyExclusion? exclusion = result
                .FirstOrDefault(item => string.Equals(item.Currency, group.Key, StringComparison.Ordinal));

            if (exclusion == null)
            {
                exclusion = new PnlCurrencyExclusion { Currency = group.Key };
                result.Add(exclusion);
            }

            exclusion.Adjustments += group.Count();
            exclusion.AdjustmentAmount += group.Sum(adjustment => adjustment.PenaltyAmount);
        }

        return result
            .OrderBy(exclusion => exclusion.Currency, StringComparer.Ordinal)
            .ToList();
    }
}
