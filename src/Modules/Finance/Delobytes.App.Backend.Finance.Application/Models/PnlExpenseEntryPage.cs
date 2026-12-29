using Delobytes.App.Backend.Finance.Domain.Entities;

namespace Delobytes.App.Backend.Finance.Application.Models;

/// <summary>
/// One page of periodic expenses overlapping a reporting range and the total number of matching rows.
/// </summary>
public sealed record PnlExpenseEntryPage(
    IReadOnlyList<PnlExpenseEntry> Items,
    int TotalCount);
