using Delobytes.App.Backend.Finance.Application.Interfaces;
using Delobytes.App.Backend.Finance.Domain;
using Delobytes.App.Backend.Finance.Domain.Entities;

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
}
