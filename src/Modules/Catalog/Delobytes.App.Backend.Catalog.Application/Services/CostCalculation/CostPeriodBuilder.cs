namespace Delobytes.App.Backend.Catalog.Application.Services.CostCalculation;

/// <summary>
/// Collapses per-date cost calculations into periods of constant cost.
/// The caller owns ordering and deduplication of dates, because only it knows where the dates came
/// from; this builder only merges neighbouring dates whose cost is identical.
/// </summary>
public static class CostPeriodBuilder
{
    /// <summary>
    /// Builds periods from cost calculations ordered by date ascending with at most one row per date.
    /// </summary>
    /// <param name="breakdowns">Calculations ordered by <see cref="CostBreakdown.AsOfDate"/>.</param>
    /// <returns>
    /// Periods in the same order. The last one is open: <see cref="CostPeriod.ValidTo"/> is null
    /// because nothing later than the newest calculation is known.
    /// </returns>
    public static IReadOnlyList<CostPeriod> Build(IReadOnlyList<CostBreakdown> breakdowns)
    {
        if (breakdowns.Count == 0)
        {
            return Array.Empty<CostPeriod>();
        }

        List<CostPeriod> periods = new List<CostPeriod>();
        CostBreakdown current = breakdowns[0];

        for (int index = 1; index < breakdowns.Count; index++)
        {
            CostBreakdown next = breakdowns[index];

            if (CostsAreEqual(current, next))
            {
                continue;
            }

            // ValidTo is the first date the cost no longer applies, matching the half-open
            // [ValidFrom, ValidTo) intervals the rest of the cost inputs use.
            periods.Add(new CostPeriod(current.AsOfDate, next.AsOfDate, current.TotalCost, current.Basis, current.IsComplete));
            current = next;
        }

        periods.Add(new CostPeriod(current.AsOfDate, null, current.TotalCost, current.Basis, current.IsComplete));

        return periods;
    }

    /// <summary>
    /// A period is one continuous cost, so any difference a reader can see — total, basis or
    /// completeness — starts a new period even when the total stayed the same.
    /// </summary>
    private static bool CostsAreEqual(CostBreakdown left, CostBreakdown right)
    {
        return left.TotalCost == right.TotalCost
            && left.Basis == right.Basis
            && left.IsComplete == right.IsComplete;
    }
}
