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
    /// Lists one page of the current expenses whose period overlaps the requested range. A channel
    /// filter keeps only the expenses tied to that channel; tenant-level expenses (ChannelId null)
    /// are returned only when no channel filter is applied. A newer report instance supersedes an
    /// older row instead of overwriting it.
    /// </summary>
    public Task<PnlExpenseEntryPage> ListEntriesAsync(
        DateOnly from,
        DateOnly to,
        Guid? channelId,
        Guid? categoryId,
        string? currency,
        int skip,
        int take,
        CancellationToken cancellationToken);

    /// <summary>
    /// Returns the exact per-category sum of the current expenses whose period overlaps the requested
    /// range, with each entry's share prorated by the days inside the range. A channel filter keeps
    /// only the expenses tied to that channel; tenant-level expenses are included only without it.
    /// The caller rounds the category totals once instead of rounding every entry.
    /// </summary>
    public Task<IReadOnlyList<PnlExpenseCategoryAmount>> SumCurrentByCategoryAsync(
        DateOnly from,
        DateOnly to,
        Guid? channelId,
        Guid? categoryId,
        string? currency,
        CancellationToken cancellationToken);

    /// <summary>
    /// Returns the current expense entries whose period overlaps the requested range, so a report
    /// can prorate them into its own periods without rounding intermediate shares.
    /// </summary>
    public Task<IReadOnlyList<PnlExpenseEntry>> LoadCurrentEntriesAsync(
        DateOnly from,
        DateOnly to,
        Guid? channelId,
        string currency,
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
