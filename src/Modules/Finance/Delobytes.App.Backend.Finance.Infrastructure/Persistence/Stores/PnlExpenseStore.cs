using System.Globalization;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Finance.Application.Expenses;
using Delobytes.App.Backend.Finance.Application.Interfaces;
using Delobytes.App.Backend.Finance.Application.Models;
using Delobytes.App.Backend.Finance.Domain;
using Delobytes.App.Backend.Finance.Domain.Entities;
using Delobytes.App.Backend.Finance.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Delobytes.App.Backend.Finance.Infrastructure.Persistence.Stores;

/// <summary>
/// EF Core implementation of <see cref="IPnlExpenseStore"/>.
/// </summary>
public class PnlExpenseStore : IPnlExpenseStore
{
    private const int MaxImportAttempts = 3;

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
            await EnsureSystemDefaultsAsync(cancellationToken);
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

        try
        {
            await _context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (PostgresErrorHelper.IsUniqueViolation(ex))
        {
            throw new AppException(
                ErrorCodes.Common.Conflict,
                "Категория с таким названием уже существует.",
                ex);
        }
    }

    /// <inheritdoc/>
    public async Task<PnlExpenseEntryPage> ListEntriesAsync(
        DateOnly from,
        DateOnly to,
        Guid? channelId,
        Guid? categoryId,
        string? currency,
        int skip,
        int take,
        CancellationToken cancellationToken)
    {
        IQueryable<PnlExpenseEntry> query = BuildOverlapQuery(from, to, channelId, categoryId, currency)
            .Where(entry => entry.SupersededByEntryId == null);

        int totalCount = await query.CountAsync(cancellationToken);

        List<PnlExpenseEntry> items = await query
            .OrderByDescending(entry => entry.PeriodFrom)
            .ThenByDescending(entry => entry.CreatedAt)
            .ThenBy(entry => entry.Id)
            .Skip(Math.Max(0, skip))
            .Take(Math.Max(0, take))
            .ToListAsync(cancellationToken);

        return new PnlExpenseEntryPage(items, totalCount);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<PnlExpenseCategoryAmount>> SumCurrentByCategoryAsync(
        DateOnly from,
        DateOnly to,
        Guid? channelId,
        Guid? categoryId,
        string? currency,
        CancellationToken cancellationToken)
    {
        IQueryable<PnlExpenseEntry> query = BuildOverlapQuery(from, to, channelId, categoryId, currency)
            .Where(entry => entry.SupersededByEntryId == null);

        var totals = await query
            .Select(entry => new
            {
                entry.CategoryId,
                SignedAmount = entry.Direction == PnlEntryDirection.Expense ? entry.Amount : -entry.Amount,
                PeriodDays = entry.PeriodTo.DayNumber - entry.PeriodFrom.DayNumber + 1,
                OverlapDays = (entry.PeriodTo < to ? entry.PeriodTo : to).DayNumber
                    - (entry.PeriodFrom > from ? entry.PeriodFrom : from).DayNumber + 1,
            })
            .GroupBy(entry => entry.CategoryId)
            .Select(group => new
            {
                CategoryId = group.Key,
                Amount = group.Sum(entry =>
                    entry.SignedAmount * entry.OverlapDays / entry.PeriodDays),
            })
            .Where(total => total.Amount != 0m)
            .ToListAsync(cancellationToken);

        return totals
            .Select(total => new PnlExpenseCategoryAmount(total.CategoryId, total.Amount))
            .ToList();
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<PnlExpenseEntry>> LoadCurrentEntriesAsync(
        DateOnly from,
        DateOnly to,
        Guid? channelId,
        string currency,
        CancellationToken cancellationToken)
    {
        return await BuildOverlapQuery(from, to, channelId, categoryId: null, currency)
            .Where(entry => entry.SupersededByEntryId == null)
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public Task<PnlExpenseEntry?> FindEntryAsync(Guid entryId, CancellationToken cancellationToken)
    {
        return _context.PnlExpenseEntries
            .FirstOrDefaultAsync(
                entry => entry.Id == entryId && entry.SupersededByEntryId == null,
                cancellationToken);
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
        ArgumentNullException.ThrowIfNull(entries);

        if (entries.Count == 0)
        {
            return new PnlExpenseImportResult(0, 0, 0, 0, 0);
        }

        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return await ImportEntriesOnceAsync(entries, cancellationToken);
            }
            catch (DbUpdateException ex) when (attempt < MaxImportAttempts && PostgresErrorHelper.IsUniqueViolation(ex))
            {
                foreach (PnlExpenseEntry entry in entries)
                {
                    entry.SupersededByEntryId = null;
                    entry.SupersededAt = null;
                }

                _context.ChangeTracker.Clear();
            }
        }
    }

    private async Task<PnlExpenseImportResult> ImportEntriesOnceAsync(
        IReadOnlyCollection<PnlExpenseEntry> entries,
        CancellationToken cancellationToken)
    {
        List<PnlExpenseEntry> candidates = new();
        HashSet<ExpenseImportIdentity> batchIdentities = new();
        int duplicates = 0;
        int failed = 0;

        foreach (PnlExpenseEntry entry in entries)
        {
            if (IsInvalid(entry))
            {
                failed++;
                continue;
            }

            ExpenseImportIdentity identity = new(
                entry.Source,
                entry.ChannelId!.Value,
                entry.CategoryId,
                entry.ReportInstanceKey!,
                entry.ExternalEntryId!);

            if (batchIdentities.Add(identity))
            {
                candidates.Add(entry);
            }
            else
            {
                duplicates++;
            }
        }

        List<PnlExpenseEntry> valid = KeepLatestPerLogicalEntry(candidates, ref duplicates);

        if (valid.Count == 0)
        {
            return new PnlExpenseImportResult(0, duplicates, 0, 0, failed);
        }

        Dictionary<ExpenseComparisonKey, PnlExpenseEntry> current = await LoadCurrentByComparisonKeyAsync(
            valid,
            cancellationToken);
        DateTimeOffset now = _timeProvider.GetUtcNow();
        List<PnlExpenseEntry> appended = new();
        int supersededCount = 0;
        int updatedCount = 0;
        bool hasInPlaceUpdates = false;

        foreach (PnlExpenseEntry incoming in valid)
        {
            ExpenseComparisonKey key = ComparisonKeyOf(incoming);

            if (current.TryGetValue(key, out PnlExpenseEntry? stored))
            {
                int ordering = CompareInstanceKeys(stored.ReportInstanceKey, incoming.ReportInstanceKey);

                if (ordering > 0 || (ordering == 0 && HasSameImportedValues(stored, incoming)))
                {
                    duplicates++;
                    continue;
                }

                if (ordering == 0)
                {
                    stored.Amount = incoming.Amount;
                    stored.Direction = incoming.Direction;
                    stored.Currency = incoming.Currency;
                    stored.DocumentDate = incoming.DocumentDate;
                    stored.PeriodFrom = incoming.PeriodFrom;
                    stored.PeriodTo = incoming.PeriodTo;
                    stored.UnitNumber = incoming.UnitNumber;
                    stored.UpdatedAt = now;
                    updatedCount++;
                    hasInPlaceUpdates = true;
                    continue;
                }

                PrepareIncoming(incoming, now);
                stored.SupersededByEntryId = incoming.Id;
                stored.SupersededAt = now;
                supersededCount++;
            }
            else
            {
                PrepareIncoming(incoming, now);
            }

            appended.Add(incoming);
            current[key] = incoming;
        }

        if (appended.Count > 0)
        {
            if (supersededCount > 0)
            {
                await SupersedeAndAppendAsync(appended, cancellationToken);
            }
            else
            {
                _context.PnlExpenseEntries.AddRange(appended);
                await _context.SaveChangesAsync(cancellationToken);
            }
        }
        else if (hasInPlaceUpdates)
        {
            await _context.SaveChangesAsync(cancellationToken);
        }

        return new PnlExpenseImportResult(appended.Count, duplicates, supersededCount, updatedCount, failed);
    }

    private async Task SupersedeAndAppendAsync(
        IReadOnlyList<PnlExpenseEntry> appended,
        CancellationToken cancellationToken)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);

        // Save the supersede flags first: the partial unique index allows only one current row
        // per logical expense, so the old row must leave the index before the replacement enters.
        await _context.SaveChangesAsync(cancellationToken);
        _context.PnlExpenseEntries.AddRange(appended);
        await _context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task<Dictionary<ExpenseComparisonKey, PnlExpenseEntry>> LoadCurrentByComparisonKeyAsync(
        IReadOnlyList<PnlExpenseEntry> valid,
        CancellationToken cancellationToken)
    {
        HashSet<ExpenseComparisonKey> requestedKeys = valid
            .Select(ComparisonKeyOf)
            .ToHashSet();
        List<string> externalEntryIds = valid
            .Select(entry => entry.ExternalEntryId!)
            .Distinct()
            .ToList();

        List<PnlExpenseEntry> existing = await _context.PnlExpenseEntries
            .Where(entry => entry.SupersededByEntryId == null
                && entry.ExternalEntryId != null
                && entry.ChannelId != null
                && externalEntryIds.Contains(entry.ExternalEntryId))
            .ToListAsync(cancellationToken);

        Dictionary<ExpenseComparisonKey, PnlExpenseEntry> current = new();

        foreach (PnlExpenseEntry entry in existing)
        {
            ExpenseComparisonKey key = ComparisonKeyOf(entry);

            if (!requestedKeys.Contains(key))
            {
                continue;
            }

            if (!current.TryGetValue(key, out PnlExpenseEntry? stored)
                || CompareInstanceKeys(stored.ReportInstanceKey, entry.ReportInstanceKey) < 0)
            {
                current[key] = entry;
            }
        }

        return current;
    }

    private static List<PnlExpenseEntry> KeepLatestPerLogicalEntry(
        IReadOnlyList<PnlExpenseEntry> candidates,
        ref int duplicates)
    {
        Dictionary<ExpenseComparisonKey, PnlExpenseEntry> latest = new();

        foreach (PnlExpenseEntry entry in candidates)
        {
            ExpenseComparisonKey key = ComparisonKeyOf(entry);

            if (!latest.TryGetValue(key, out PnlExpenseEntry? stored))
            {
                latest[key] = entry;
                continue;
            }

            duplicates++;

            if (CompareInstanceKeys(stored.ReportInstanceKey, entry.ReportInstanceKey) < 0)
            {
                latest[key] = entry;
            }
        }

        return latest.Values.ToList();
    }

    private async Task EnsureSystemDefaultsAsync(CancellationToken cancellationToken)
    {
        for (int attempt = 0; attempt < 2; attempt++)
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

            if (!added)
            {
                return;
            }

            try
            {
                await _context.SaveChangesAsync(cancellationToken);
                return;
            }
            catch (DbUpdateException ex) when (PostgresErrorHelper.IsUniqueViolation(ex))
            {
                List<EntityEntry<PnlExpenseCategory>> addedEntries = _context.ChangeTracker
                    .Entries<PnlExpenseCategory>()
                    .Where(entry => entry.State == EntityState.Added)
                    .ToList();

                foreach (EntityEntry<PnlExpenseCategory> entry in addedEntries)
                {
                    entry.State = EntityState.Detached;
                }
            }
        }
    }

    private IQueryable<PnlExpenseEntry> BuildOverlapQuery(
        DateOnly from,
        DateOnly to,
        Guid? channelId,
        Guid? categoryId,
        string? currency)
    {
        IQueryable<PnlExpenseEntry> query = _context.PnlExpenseEntries
            .AsNoTracking()
            .Where(entry => entry.PeriodFrom <= to && entry.PeriodTo >= from);

        if (channelId.HasValue)
        {
            Guid channel = channelId.Value;
            query = query.Where(entry => entry.ChannelId == channel);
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

        return query;
    }

    private static bool IsInvalid(PnlExpenseEntry entry)
    {
        return entry.Amount < 0m
            || entry.ChannelId == null
            || entry.Source == PnlExpenseSource.Manual
            || string.IsNullOrWhiteSpace(entry.ReportInstanceKey)
            || string.IsNullOrWhiteSpace(entry.ExternalEntryId)
            || entry.PeriodFrom > entry.PeriodTo;
    }

    private static void PrepareIncoming(PnlExpenseEntry entry, DateTimeOffset now)
    {
        if (entry.Id == Guid.Empty)
        {
            entry.Id = Guid.NewGuid();
        }

        if (entry.CreatedAt == default)
        {
            entry.CreatedAt = now;
        }
    }

    private static ExpenseComparisonKey ComparisonKeyOf(PnlExpenseEntry entry)
    {
        return new ExpenseComparisonKey(
            entry.Source,
            entry.ChannelId!.Value,
            entry.CategoryId,
            entry.ExternalEntryId!);
    }

    private static int CompareInstanceKeys(string? storedKey, string? incomingKey)
    {
        return InstanceOrdering(storedKey).CompareTo(InstanceOrdering(incomingKey));
    }

    private static bool HasSameImportedValues(PnlExpenseEntry stored, PnlExpenseEntry incoming)
    {
        return stored.Amount == incoming.Amount
            && stored.Direction == incoming.Direction
            && string.Equals(stored.Currency, incoming.Currency, StringComparison.Ordinal)
            && stored.DocumentDate == incoming.DocumentDate
            && stored.PeriodFrom == incoming.PeriodFrom
            && stored.PeriodTo == incoming.PeriodTo
            && string.Equals(stored.UnitNumber, incoming.UnitNumber, StringComparison.Ordinal);
    }

    private static (DateOnly Date, long ReportId) InstanceOrdering(string? reportInstanceKey)
    {
        if (string.IsNullOrEmpty(reportInstanceKey))
        {
            return (DateOnly.MinValue, 0);
        }

        int separator = reportInstanceKey.IndexOf(':', StringComparison.Ordinal);

        if (separator < 0)
        {
            return (DateOnly.MinValue, 0);
        }

        long.TryParse(
            reportInstanceKey[..separator],
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out long reportId);

        string datePart = reportInstanceKey[(separator + 1)..];
        DateOnly date = DateOnly.MinValue;

        if (!DateOnly.TryParse(datePart, CultureInfo.InvariantCulture, DateTimeStyles.None, out date)
            && DateTimeOffset.TryParse(
                datePart,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal,
                out DateTimeOffset moment))
        {
            date = DateOnly.FromDateTime(moment.UtcDateTime);
        }

        return (date, reportId);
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
