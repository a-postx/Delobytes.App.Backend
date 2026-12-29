using System.Globalization;
using Delobytes.App.Backend.Finance.Application.Interfaces;
using Delobytes.App.Backend.Finance.Application.Models;
using Delobytes.App.Backend.Finance.Domain;
using Delobytes.App.Backend.Finance.Domain.Entities;
using Delobytes.App.Backend.Finance.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Delobytes.App.Backend.Finance.Infrastructure.Persistence.Stores;

/// <summary>
/// EF Core implementation of <see cref="IPnlExpenseStore"/>.
/// </summary>
public class PnlExpenseStore : IPnlExpenseStore
{
    private readonly FinanceDbContext _context;
    private readonly TimeProvider _timeProvider;

    /// <param name="context">Finance database context.</param>
    /// <param name="timeProvider">Clock source.</param>
    public PnlExpenseStore(FinanceDbContext context, TimeProvider timeProvider)
    {
        _context = context;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<PnlExpenseCategory>> GetCategoriesAsync(
        bool ensureSystemDefaults,
        CancellationToken cancellationToken)
    {
        if (ensureSystemDefaults)
        {
            HashSet<string> existingCodes = (await _context.PnlExpenseCategories
                .AsNoTracking()
                .Select(category => category.Code)
                .ToListAsync(cancellationToken))
                .ToHashSet(StringComparer.Ordinal);

            DateTimeOffset now = _timeProvider.GetUtcNow();
            bool added = false;

            foreach (PnlExpenseCategorySeed seed in PnlExpenseDefaults.Categories)
            {
                if (existingCodes.Contains(seed.Code))
                {
                    continue;
                }

                _context.PnlExpenseCategories.Add(new PnlExpenseCategory
                {
                    Id = Guid.NewGuid(),
                    Code = seed.Code,
                    Name = seed.Name,
                    IsSystem = true,
                    SortOrder = seed.SortOrder,
                    CreatedAt = now,
                });

                added = true;
            }

            if (added)
            {
                await _context.SaveChangesAsync(cancellationToken);
            }
        }

        return await _context.PnlExpenseCategories
            .AsNoTracking()
            .OrderBy(category => category.SortOrder)
            .ThenBy(category => category.Name)
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public Task<PnlExpenseCategory?> FindCategoryAsync(Guid categoryId, CancellationToken cancellationToken)
    {
        return _context.PnlExpenseCategories
            .AsNoTracking()
            .FirstOrDefaultAsync(category => category.Id == categoryId, cancellationToken);
    }

    /// <inheritdoc/>
    public async Task AddCategoryAsync(PnlExpenseCategory category, CancellationToken cancellationToken)
    {
        _context.PnlExpenseCategories.Add(category);
        await _context.SaveChangesAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<PnlExpenseEntry>> ListEntriesAsync(
        DateOnly from,
        DateOnly to,
        Guid? channelId,
        Guid? categoryId,
        string? currency,
        CancellationToken cancellationToken)
    {
        IQueryable<PnlExpenseEntry> query = _context.PnlExpenseEntries
            .AsNoTracking()
            .Where(entry => entry.PeriodFrom <= to && entry.PeriodTo >= from);

        if (channelId.HasValue)
        {
            Guid channel = channelId.Value;
            query = query.Where(entry => entry.ChannelId == null || entry.ChannelId == channel);
        }

        if (categoryId.HasValue)
        {
            Guid category = categoryId.Value;
            query = query.Where(entry => entry.CategoryId == category);
        }

        if (!string.IsNullOrWhiteSpace(currency))
        {
            query = query.Where(entry => entry.Currency == currency);
        }

        return await query
            .OrderByDescending(entry => entry.PeriodFrom)
            .ThenByDescending(entry => entry.CreatedAt)
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public Task<PnlExpenseEntry?> FindEntryAsync(Guid entryId, CancellationToken cancellationToken)
    {
        return _context.PnlExpenseEntries
            .FirstOrDefaultAsync(entry => entry.Id == entryId, cancellationToken);
    }

    /// <inheritdoc/>
    public async Task AddEntryAsync(PnlExpenseEntry entry, CancellationToken cancellationToken)
    {
        _context.PnlExpenseEntries.Add(entry);
        await _context.SaveChangesAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public async Task UpdateEntryAsync(PnlExpenseEntry entry, CancellationToken cancellationToken)
    {
        _context.PnlExpenseEntries.Update(entry);
        await _context.SaveChangesAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public async Task DeleteEntryAsync(PnlExpenseEntry entry, CancellationToken cancellationToken)
    {
        _context.PnlExpenseEntries.Remove(entry);
        await _context.SaveChangesAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<PnlExpenseImportResult> ImportEntriesAsync(
        IReadOnlyCollection<PnlExpenseEntry> entries,
        CancellationToken cancellationToken)
    {
        if (entries.Count == 0)
        {
            return new PnlExpenseImportResult(0, 0, 0, 0);
        }

        List<PnlExpenseEntry> valid = new();
        HashSet<ExpenseImportIdentity> batchIdentities = new();
        int duplicates = 0;
        int failed = 0;

        foreach (PnlExpenseEntry entry in entries)
        {
            if (entry.Amount < 0m
                || entry.ChannelId == null
                || entry.Source == PnlExpenseSource.Manual
                || string.IsNullOrWhiteSpace(entry.ReportInstanceKey)
                || string.IsNullOrWhiteSpace(entry.ExternalEntryId)
                || entry.PeriodFrom > entry.PeriodTo)
            {
                failed++;
                continue;
            }

            ExpenseImportIdentity identity = new(
                entry.Source,
                entry.ChannelId.Value,
                entry.CategoryId,
                entry.ReportInstanceKey,
                entry.ExternalEntryId);

            if (!batchIdentities.Add(identity))
            {
                duplicates++;
                continue;
            }

            valid.Add(entry);
        }

        if (valid.Count == 0)
        {
            return new PnlExpenseImportResult(0, duplicates, 0, failed);
        }

        List<Guid> channelIds = valid.Select(entry => entry.ChannelId!.Value).Distinct().ToList();
        List<string> externalEntryIds = valid.Select(entry => entry.ExternalEntryId!).Distinct().ToList();

        List<PnlExpenseEntry> existing = await _context.PnlExpenseEntries
            .Where(entry => entry.ChannelId != null
                && channelIds.Contains(entry.ChannelId.Value)
                && entry.ExternalEntryId != null
                && externalEntryIds.Contains(entry.ExternalEntryId)
                && entry.Source != PnlExpenseSource.Manual)
            .ToListAsync(cancellationToken);

        Dictionary<ExpenseComparisonKey, PnlExpenseEntry> current = new();

        foreach (PnlExpenseEntry entry in existing)
        {
            ExpenseComparisonKey key = ComparisonKeyOf(entry);

            if (!current.ContainsKey(key))
            {
                current.Add(key, entry);
            }
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        int appended = 0;
        int superseded = 0;
        bool hasChanges = false;

        foreach (PnlExpenseEntry incoming in valid)
        {
            ExpenseComparisonKey comparisonKey = ComparisonKeyOf(incoming);

            if (current.TryGetValue(comparisonKey, out PnlExpenseEntry? stored))
            {
                if (string.Equals(stored.ReportInstanceKey, incoming.ReportInstanceKey, StringComparison.Ordinal)
                    || InstanceOrdering(stored.ReportInstanceKey) >= InstanceOrdering(incoming.ReportInstanceKey))
                {
                    duplicates++;
                    continue;
                }

                stored.ReportInstanceKey = incoming.ReportInstanceKey;
                stored.Amount = incoming.Amount;
                stored.Direction = incoming.Direction;
                stored.Currency = incoming.Currency;
                stored.DocumentDate = incoming.DocumentDate;
                stored.PeriodFrom = incoming.PeriodFrom;
                stored.PeriodTo = incoming.PeriodTo;
                stored.UpdatedAt = now;
                superseded++;
                hasChanges = true;
                continue;
            }

            if (incoming.Id == Guid.Empty)
            {
                incoming.Id = Guid.NewGuid();
            }

            if (incoming.CreatedAt == default)
            {
                incoming.CreatedAt = now;
            }

            _context.PnlExpenseEntries.Add(incoming);
            current.Add(comparisonKey, incoming);
            appended++;
            hasChanges = true;
        }

        if (hasChanges)
        {
            await _context.SaveChangesAsync(cancellationToken);
        }

        return new PnlExpenseImportResult(appended, duplicates, superseded, failed);
    }

    private static ExpenseComparisonKey ComparisonKeyOf(PnlExpenseEntry entry)
    {
        return new ExpenseComparisonKey(
            entry.Source,
            entry.ChannelId!.Value,
            entry.CategoryId,
            entry.ExternalEntryId!);
    }

    private static DateOnly InstanceOrdering(string? reportInstanceKey)
    {
        if (string.IsNullOrEmpty(reportInstanceKey))
        {
            return DateOnly.MinValue;
        }

        int separator = reportInstanceKey.IndexOf(':', StringComparison.Ordinal);

        if (separator >= 0
            && DateOnly.TryParse(
                reportInstanceKey[(separator + 1)..],
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out DateOnly parsed))
        {
            return parsed;
        }

        return DateOnly.MinValue;
    }

    private readonly record struct ExpenseComparisonKey(
        PnlExpenseSource Source,
        Guid ChannelId,
        Guid CategoryId,
        string ExternalEntryId);

    private readonly record struct ExpenseImportIdentity(
        PnlExpenseSource Source,
        Guid ChannelId,
        Guid CategoryId,
        string ReportInstanceKey,
        string ExternalEntryId);
}
