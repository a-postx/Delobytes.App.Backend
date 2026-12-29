using Delobytes.App.Backend.Finance.Application.Interfaces;
using Delobytes.App.Backend.Finance.Domain;
using Delobytes.App.Backend.Finance.Domain.Entities;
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
}
