using Delobytes.App.Backend.Finance.Application.Models;
using Delobytes.App.Backend.Finance.Domain.Entities;

namespace Delobytes.App.Backend.Finance.Application.Interfaces;

/// <summary>
/// Storage port of the periodic expense ledger and its categories.
/// </summary>
public interface IPnlExpenseStore
{
    /// <summary>
    /// Returns the tenant's expense categories. When <paramref name="ensureSystemDefaults"/> is
    /// true, the seeded categories missing from the tenant are created first.
    /// </summary>
    public Task<IReadOnlyList<PnlExpenseCategory>> GetCategoriesAsync(
        bool ensureSystemDefaults,
        CancellationToken cancellationToken);

    public Task<PnlExpenseCategory?> FindCategoryAsync(Guid categoryId, CancellationToken cancellationToken);

    public Task AddCategoryAsync(PnlExpenseCategory category, CancellationToken cancellationToken);

    /// <summary>
    /// Lists the expenses whose period overlaps the requested range. A channel filter keeps the
    /// channel's own expenses and the tenant-level ones, which cannot be tied to a channel.
    /// </summary>
    public Task<IReadOnlyList<PnlExpenseEntry>> ListEntriesAsync(
        DateOnly from,
        DateOnly to,
        Guid? channelId,
        Guid? categoryId,
        string? currency,
        CancellationToken cancellationToken);

    public Task<PnlExpenseEntry?> FindEntryAsync(Guid entryId, CancellationToken cancellationToken);

    public Task AddEntryAsync(PnlExpenseEntry entry, CancellationToken cancellationToken);

    public Task UpdateEntryAsync(PnlExpenseEntry entry, CancellationToken cancellationToken);

    public Task DeleteEntryAsync(PnlExpenseEntry entry, CancellationToken cancellationToken);

    /// <summary>
    /// Imports channel-reported periodic expenses. An expense already present with the same report
    /// instance is a duplicate; a newer report instance replaces the current row.
    /// </summary>
    public Task<PnlExpenseImportResult> ImportEntriesAsync(
        IReadOnlyCollection<PnlExpenseEntry> entries,
        CancellationToken cancellationToken);
}
