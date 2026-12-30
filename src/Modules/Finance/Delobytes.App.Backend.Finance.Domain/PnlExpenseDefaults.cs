using Delobytes.App.Backend.Contracts.Accounting;

namespace Delobytes.App.Backend.Finance.Domain;

/// <summary>
/// The system expense categories every tenant starts with. Stored as rows per tenant so a tenant
/// can extend the list with its own categories.
/// </summary>
public static class PnlExpenseDefaults
{
    /// <summary>
    /// Gets the seeded categories in display order.
    /// </summary>
    public static IReadOnlyList<PnlExpenseCategorySeed> Categories { get; } = new[]
    {
        new PnlExpenseCategorySeed(FinanceExpenseCategoryCodes.Storage, "Хранение", 10),
        new PnlExpenseCategorySeed(FinanceExpenseCategoryCodes.Advertising, "Реклама", 20),
    };
}

/// <summary>
/// Description of a seeded expense category.
/// </summary>
public sealed record PnlExpenseCategorySeed(
    string Code,
    string Name,
    int SortOrder);
