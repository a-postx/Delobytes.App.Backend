namespace Delobytes.App.Backend.Finance.Application.Models;

/// <summary>
/// Outcome of importing a batch of periodic expenses into the expense ledger.
/// </summary>
public sealed record PnlExpenseImportResult(
    int Appended,
    int Duplicates,
    int Superseded,
    int Updated,
    int Failed);
