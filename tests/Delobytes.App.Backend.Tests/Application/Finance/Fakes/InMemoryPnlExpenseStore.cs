using System.Globalization;
using Delobytes.App.Backend.Finance.Application.Expenses;
using Delobytes.App.Backend.Finance.Application.Interfaces;
using Delobytes.App.Backend.Finance.Application.Models;
using Delobytes.App.Backend.Finance.Domain;
using Delobytes.App.Backend.Finance.Domain.Entities;
using Delobytes.App.Backend.Finance.Domain.Enums;

namespace Delobytes.App.Backend.Tests.Application.Finance.Fakes;

internal sealed class InMemoryPnlExpenseStore : IPnlExpenseStore
{
    public List<PnlExpenseCategory> Categories { get; } = new List<PnlExpenseCategory>();

    public List<PnlExpenseEntry> Entries { get; } = new List<PnlExpenseEntry>();

    public bool DefaultsSeeded { get; private set; }

    public int EnsureSystemDefaultsCalls { get; private set; }

    public Task<IReadOnlyList<PnlExpenseCategory>> GetCategoriesAsync(
        bool ensureSystemDefaults,
        CancellationToken cancellationToken)
    {
        if (ensureSystemDefaults)
        {
            EnsureSystemDefaultsCalls++;
        }

        if (ensureSystemDefaults && !DefaultsSeeded)
        {
            DefaultsSeeded = true;

            foreach (PnlExpenseCategorySeed seed in PnlExpenseDefaults.Categories)
            {
                Categories.Add(new PnlExpenseCategory
                {
                    Id = Guid.NewGuid(),
                    Code = seed.Code,
                    Name = seed.Name,
                    IsSystem = true,
                    SortOrder = seed.SortOrder,
                });
            }
        }

        return Task.FromResult<IReadOnlyList<PnlExpenseCategory>>(
            Categories
                .OrderBy(category => category.SortOrder)
                .ThenBy(category => category.Name, StringComparer.OrdinalIgnoreCase)
                .ToList());
    }

    public Task<PnlExpenseCategory?> FindCategoryAsync(Guid categoryId, CancellationToken cancellationToken)
    {
        return Task.FromResult(Categories.FirstOrDefault(category => category.Id == categoryId));
    }

    public Task AddCategoryAsync(PnlExpenseCategory category, CancellationToken cancellationToken)
    {
        Categories.Add(category);
        return Task.CompletedTask;
    }

    public Task<PnlExpenseEntryPage> ListEntriesAsync(
        DateOnly from,
        DateOnly to,
        Guid? channelId,
        Guid? categoryId,
        string? currency,
        int skip,
        int take,
        CancellationToken cancellationToken)
    {
        List<PnlExpenseEntry> matching = FilterEntries(from, to, channelId, categoryId, currency)
            .OrderByDescending(entry => entry.PeriodFrom)
            .ThenByDescending(entry => entry.CreatedAt)
            .ThenBy(entry => entry.Id)
            .ToList();

        List<PnlExpenseEntry> page = matching
            .Skip(Math.Max(0, skip))
            .Take(Math.Max(0, take))
            .ToList();

        return Task.FromResult(new PnlExpenseEntryPage(page, matching.Count));
    }

    public Task<IReadOnlyList<PnlExpenseCategoryAmount>> SumCurrentByCategoryAsync(
        DateOnly from,
        DateOnly to,
        Guid? channelId,
        Guid? categoryId,
        string? currency,
        CancellationToken cancellationToken)
    {
        Dictionary<Guid, decimal> amounts = new();

        foreach (PnlExpenseEntry entry in FilterEntries(from, to, channelId, categoryId, currency))
        {
            decimal amount = PnlExpenseCalculator.ExactCost(entry, from, to);

            if (amount == 0m)
            {
                continue;
            }

            amounts[entry.CategoryId] = amounts.GetValueOrDefault(entry.CategoryId) + amount;
        }

        IReadOnlyList<PnlExpenseCategoryAmount> result = amounts
            .Select(pair => new PnlExpenseCategoryAmount(pair.Key, pair.Value))
            .ToList();

        return Task.FromResult(result);
    }

    public Task<IReadOnlyList<PnlExpenseEntry>> LoadCurrentEntriesAsync(
        DateOnly from,
        DateOnly to,
        Guid? channelId,
        string currency,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<PnlExpenseEntry> result = FilterEntries(from, to, channelId, categoryId: null, currency)
            .ToList();

        return Task.FromResult(result);
    }

    public Task<PnlExpenseEntry?> FindEntryAsync(Guid entryId, CancellationToken cancellationToken)
    {
        return Task.FromResult(Entries.FirstOrDefault(entry =>
            entry.Id == entryId && entry.SupersededByEntryId == null));
    }

    public Task AddEntryAsync(PnlExpenseEntry entry, CancellationToken cancellationToken)
    {
        Entries.Add(entry);
        return Task.CompletedTask;
    }

    public Task UpdateEntryAsync(PnlExpenseEntry entry, CancellationToken cancellationToken)
    {
        int index = Entries.FindIndex(existing => existing.Id == entry.Id);

        if (index >= 0)
        {
            Entries[index] = entry;
        }

        return Task.CompletedTask;
    }

    public Task DeleteEntryAsync(PnlExpenseEntry entry, CancellationToken cancellationToken)
    {
        Entries.RemoveAll(existing => existing.Id == entry.Id);
        return Task.CompletedTask;
    }

    public Task<PnlExpenseImportResult> ImportEntriesAsync(
        IReadOnlyCollection<PnlExpenseEntry> entries,
        CancellationToken cancellationToken)
    {
        if (entries.Count == 0)
        {
            return Task.FromResult(new PnlExpenseImportResult(0, 0, 0, 0, 0));
        }

        List<PnlExpenseEntry> candidates = new();
        HashSet<(PnlExpenseSource Source, Guid ChannelId, Guid CategoryId, string ReportInstanceKey, string ExternalEntryId)> identities = new();
        int duplicates = 0;
        int failed = 0;

        foreach (PnlExpenseEntry incoming in entries)
        {
            if (incoming.Amount < 0m
                || incoming.ChannelId == null
                || incoming.Source == PnlExpenseSource.Manual
                || string.IsNullOrWhiteSpace(incoming.ReportInstanceKey)
                || string.IsNullOrWhiteSpace(incoming.ExternalEntryId)
                || incoming.PeriodFrom > incoming.PeriodTo)
            {
                failed++;
                continue;
            }

            (PnlExpenseSource, Guid, Guid, string, string) identity = (
                incoming.Source,
                incoming.ChannelId.Value,
                incoming.CategoryId,
                incoming.ReportInstanceKey,
                incoming.ExternalEntryId);

            if (identities.Add(identity))
            {
                candidates.Add(incoming);
            }
            else
            {
                duplicates++;
            }
        }

        Dictionary<(PnlExpenseSource, Guid, Guid, string), PnlExpenseEntry> latest = new();

        foreach (PnlExpenseEntry incoming in candidates)
        {
            (PnlExpenseSource, Guid, Guid, string) key = ComparisonKeyOf(incoming);

            if (!latest.TryGetValue(key, out PnlExpenseEntry? stored))
            {
                latest[key] = incoming;
                continue;
            }

            duplicates++;

            if (CompareInstanceKeys(stored.ReportInstanceKey, incoming.ReportInstanceKey) < 0)
            {
                latest[key] = incoming;
            }
        }

        DateTimeOffset now = DateTimeOffset.UtcNow;
        int appended = 0;
        int superseded = 0;
        int updated = 0;

        foreach (PnlExpenseEntry incoming in latest.Values)
        {
            (PnlExpenseSource, Guid, Guid, string) key = ComparisonKeyOf(incoming);

            PnlExpenseEntry? existing = Entries.FirstOrDefault(entry =>
                entry.SupersededByEntryId == null && ComparisonKeyOf(entry) == key);

            if (existing != null)
            {
                int ordering = CompareInstanceKeys(existing.ReportInstanceKey, incoming.ReportInstanceKey);

                if (ordering > 0
                    || (ordering == 0 && HasSameImportedValues(existing, incoming)))
                {
                    duplicates++;
                    continue;
                }

                if (ordering == 0)
                {
                    existing.Amount = incoming.Amount;
                    existing.Direction = incoming.Direction;
                    existing.Currency = incoming.Currency;
                    existing.DocumentDate = incoming.DocumentDate;
                    existing.PeriodFrom = incoming.PeriodFrom;
                    existing.PeriodTo = incoming.PeriodTo;
                    existing.UnitNumber = incoming.UnitNumber;
                    existing.UpdatedAt = now;
                    updated++;
                    continue;
                }

                PrepareIncoming(incoming, now);
                existing.SupersededByEntryId = incoming.Id;
                existing.SupersededAt = now;
                Entries.Add(incoming);
                appended++;
                superseded++;
                continue;
            }

            PrepareIncoming(incoming, now);
            Entries.Add(incoming);
            appended++;
        }

        return Task.FromResult(new PnlExpenseImportResult(appended, duplicates, superseded, updated, failed));
    }

    private IEnumerable<PnlExpenseEntry> FilterEntries(
        DateOnly from,
        DateOnly to,
        Guid? channelId,
        Guid? categoryId,
        string? currency)
    {
        IEnumerable<PnlExpenseEntry> query = Entries
            .Where(entry => entry.SupersededByEntryId == null
                && entry.PeriodFrom <= to
                && entry.PeriodTo >= from);

        if (channelId.HasValue)
        {
            query = query.Where(entry => entry.ChannelId == channelId);
        }

        if (categoryId.HasValue)
        {
            query = query.Where(entry => entry.CategoryId == categoryId);
        }

        if (!string.IsNullOrWhiteSpace(currency))
        {
            query = query.Where(entry => entry.Currency == currency);
        }

        return query;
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

    private static (PnlExpenseSource, Guid, Guid, string) ComparisonKeyOf(PnlExpenseEntry entry)
    {
        return (entry.Source, entry.ChannelId!.Value, entry.CategoryId, entry.ExternalEntryId!);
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
}
