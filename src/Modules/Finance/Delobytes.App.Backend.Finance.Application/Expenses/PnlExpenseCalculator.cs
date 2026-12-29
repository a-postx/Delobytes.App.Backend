using Delobytes.App.Backend.Finance.Domain.Entities;
using Delobytes.App.Backend.Finance.Domain.Enums;

namespace Delobytes.App.Backend.Finance.Application.Expenses;

/// <summary>
/// Total of one periodic expense category inside the requested range.
/// </summary>
public sealed record PnlExpenseCategoryTotal(
    Guid CategoryId,
    string Name,
    decimal Amount);

/// <summary>
/// Periodic expenses folded over a requested range, in the reporting currency.
/// </summary>
public sealed record PnlExpensePeriodTotal(
    decimal Amount,
    IReadOnlyList<PnlExpenseCategoryTotal> Categories);

/// <summary>
/// Pure calculation of periodic expenses for a reporting range: an expense whose period only
/// partially intersects the range contributes the share of its days inside the range.
/// </summary>
public static class PnlExpenseCalculator
{
    /// <summary>
    /// Returns the signed cost amount of the entry that falls inside the range, rounded to kopecks.
    /// </summary>
    public static decimal EffectiveCost(PnlExpenseEntry entry, DateOnly from, DateOnly to)
    {
        int periodDays = entry.PeriodTo.DayNumber - entry.PeriodFrom.DayNumber + 1;

        if (periodDays <= 0)
        {
            return 0m;
        }

        DateOnly overlapFrom = entry.PeriodFrom > from ? entry.PeriodFrom : from;
        DateOnly overlapTo = entry.PeriodTo < to ? entry.PeriodTo : to;
        int overlapDays = overlapTo.DayNumber - overlapFrom.DayNumber + 1;

        if (overlapDays <= 0)
        {
            return 0m;
        }

        decimal share = (decimal)overlapDays / periodDays;
        decimal signedAmount = entry.Direction == PnlEntryDirection.Expense
            ? entry.Amount
            : -entry.Amount;

        return Math.Round(signedAmount * share, 2, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Folds the entries into the total and per-category breakdown of the range.
    /// </summary>
    public static PnlExpensePeriodTotal Sum(
        IReadOnlyList<PnlExpenseEntry> entries,
        IReadOnlyDictionary<Guid, PnlExpenseCategory> categories,
        DateOnly from,
        DateOnly to)
    {
        Dictionary<Guid, decimal> amounts = new();
        decimal total = 0m;

        foreach (PnlExpenseEntry entry in entries)
        {
            decimal amount = EffectiveCost(entry, from, to);

            if (amount == 0m)
            {
                continue;
            }

            total += amount;
            amounts[entry.CategoryId] = amounts.GetValueOrDefault(entry.CategoryId) + amount;
        }

        List<PnlExpenseCategoryTotal> categoryTotals = amounts
            .Where(pair => pair.Value != 0m)
            .Select(pair =>
            {
                categories.TryGetValue(pair.Key, out PnlExpenseCategory? category);

                return new PnlExpenseCategoryTotal(
                    pair.Key,
                    category?.Name ?? "Без категории",
                    pair.Value);
            })
            .OrderByDescending(item => item.Amount)
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new PnlExpensePeriodTotal(Math.Round(total, 2, MidpointRounding.AwayFromZero), categoryTotals);
    }
}
