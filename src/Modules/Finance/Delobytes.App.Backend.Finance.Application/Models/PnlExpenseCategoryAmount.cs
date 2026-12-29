namespace Delobytes.App.Backend.Finance.Application.Models;

/// <summary>
/// Exact (unrounded) sum of periodic expenses of one category over a reporting range.
/// </summary>
public sealed record PnlExpenseCategoryAmount(
    Guid CategoryId,
    decimal Amount);
