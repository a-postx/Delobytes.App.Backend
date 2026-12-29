using System.Globalization;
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

    public Task<IReadOnlyList<PnlExpenseCategory>> GetCategoriesAsync(
        bool ensureSystemDefaults,
        CancellationToken cancellationToken)
    {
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

    public Task<IReadOnlyList<PnlExpenseEntry>> ListEntriesAsync(
        DateOnly from,
        DateOnly to,
        Guid? channelId,
        Guid? categoryId,
        string? currency,
        CancellationToken cancellationToken)
    {
        IEnumerable<PnlExpenseEntry> query = Entries
            .Where(entry => entry.PeriodFrom <= to && entry.PeriodTo >= from);

        if (channelId.HasValue)
        {
            query = query.Where(entry => entry.ChannelId == null || entry.ChannelId == channelId);
        }

        if (categoryId.HasValue)
        {
            query = query.Where(entry => entry.CategoryId == categoryId);
        }

        if (!string.IsNullOrWhiteSpace(currency))
        {
            query = query.Where(entry => entry.Currency == currency);
        }

        return Task.FromResult<IReadOnlyList<PnlExpenseEntry>>(
            query
                .OrderByDescending(entry => entry.PeriodFrom)
                .ThenByDescending(entry => entry.CreatedAt)
                .ToList());
    }

    public Task<PnlExpenseEntry?> FindEntryAsync(Guid entryId, CancellationToken cancellationToken)
    {
        return Task.FromResult(Entries.FirstOrDefault(entry => entry.Id == entryId));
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
            return Task.FromResult(new PnlExpenseImportResult(0, 0, 0, 0));
        }

        int appended = 0;
        int duplicates = 0;
        int superseded = 0;
        int failed = 0;
        HashSet<(PnlExpenseSource Source, Guid ChannelId, Guid CategoryId, string ReportInstanceKey, string ExternalEntryId)> identities = new();
        DateTimeOffset now = DateTimeOffset.UtcNow;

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

            if (!identities.Add(identity))
            {
                duplicates++;
                continue;
            }

            PnlExpenseEntry? existing = Entries.FirstOrDefault(entry =>
                entry.Source == incoming.Source
                && entry.ChannelId == incoming.ChannelId
                && entry.CategoryId == incoming.CategoryId
                && string.Equals(entry.ExternalEntryId, incoming.ExternalEntryId, StringComparison.Ordinal));

            if (existing != null)
            {
                if (string.Equals(existing.ReportInstanceKey, incoming.ReportInstanceKey, StringComparison.Ordinal)
                    || InstanceOrdering(existing.ReportInstanceKey) >= InstanceOrdering(incoming.ReportInstanceKey))
                {
                    duplicates++;
                    continue;
                }

                existing.ReportInstanceKey = incoming.ReportInstanceKey;
                existing.Amount = incoming.Amount;
                existing.Direction = incoming.Direction;
                existing.Currency = incoming.Currency;
                existing.DocumentDate = incoming.DocumentDate;
                existing.PeriodFrom = incoming.PeriodFrom;
                existing.PeriodTo = incoming.PeriodTo;
                existing.UpdatedAt = now;
                superseded++;
                continue;
            }

            if (incoming.Id == Guid.Empty)
            {
                incoming.Id = Guid.NewGuid();
            }

            Entries.Add(incoming);
            appended++;
        }

        return Task.FromResult(new PnlExpenseImportResult(appended, duplicates, superseded, failed));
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
}
