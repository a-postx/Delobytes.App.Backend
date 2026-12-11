using System.Linq.Expressions;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Contracts.Errors;
using Microsoft.EntityFrameworkCore;

namespace Delobytes.App.Backend.Catalog.Infrastructure.Persistence.Repositories;

public class WorkRateRepository : IWorkRateRepository
{
    private readonly CatalogDbContext _context;

    public WorkRateRepository(CatalogDbContext context)
    {
        _context = context;
    }

    public Task<WorkRate?> GetByIdAsync(Guid id, CancellationToken ct)
    {
        return _context.WorkRates.FirstOrDefaultAsync(wr => wr.Id == id, ct);
    }

    public async Task<(int TotalCount, IReadOnlyList<WorkRate> Items)> GetPagedAsync(
        bool? isActive,
        string? search,
        int skip,
        int take,
        string? sortBy,
        bool descending,
        CancellationToken ct)
    {
        IQueryable<WorkRate> query = BuildListQuery(isActive, search);
        int totalCount = await query.CountAsync(ct);
        IQueryable<WorkRate> ordered = ApplyOrdering(query, sortBy, descending);

        List<WorkRate> items = await ordered
            .Skip(skip)
            .Take(take)
            .ToListAsync(ct);

        return (totalCount, items);
    }

    public async Task<(int Active, int Inactive, int All)> GetStatusCountsAsync(CancellationToken ct, string? search = null)
    {
        // The counters describe the same searched set the list is showing, otherwise the tabs
        // advertise totals for work rates the user cannot see under an active search.
        IQueryable<WorkRate> query = ApplySearch(_context.WorkRates.AsNoTracking(), search);

        List<StatusCountRow> rows = await query
            .GroupBy(wr => wr.IsActive)
            .Select(g => new StatusCountRow { IsActive = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        int active = rows.Where(r => r.IsActive).Sum(r => r.Count);
        int inactive = rows.Where(r => !r.IsActive).Sum(r => r.Count);
        int all = rows.Sum(r => r.Count);

        return (active, inactive, all);
    }

    public void Add(WorkRate workRate)
    {
        _context.WorkRates.Add(workRate);
    }

    public async Task<int> SaveChangesAsync(CancellationToken ct)
    {
        // Concurrency and unique-constraint violations surface as 409 with a domain code,
        // not as a raw DbUpdateException that middleware can only render as 500.
        return await _context.SaveChangesWithConflictTranslationAsync(ct);
    }

    private IQueryable<WorkRate> BuildListQuery(bool? isActive, string? search)
    {
        IQueryable<WorkRate> query = _context.WorkRates.AsNoTracking();

        if (isActive.HasValue)
        {
            bool filterActive = isActive.Value;
            query = query.Where(wr => wr.IsActive == filterActive);
        }

        return ApplySearch(query, search);
    }

    private static IQueryable<WorkRate> ApplySearch(IQueryable<WorkRate> query, string? search)
    {
        string? term = CatalogSearchTerm.Normalize(search);

        if (term is null)
        {
            return query;
        }

        // Case-insensitive substring match. Lower-casing both sides stays translatable to SQL and
        // keeps the InMemory provider used by repository tests on the same path as PostgreSQL.
        string lowered = term.ToLowerInvariant();

        return query.Where(wr => wr.Name.ToLower().Contains(lowered));
    }

    private static IQueryable<WorkRate> ApplyOrdering(IQueryable<WorkRate> query, string? sortBy, bool descending)
    {
        // Whitelist only: a client string never reaches EF.Property or an expression build.
        switch (sortBy?.ToLowerInvariant())
        {
            case "validfrom":
                // Work rates without an active wage version sort last in both directions.
                return OrderWithMissingLast(
                    query,
                    wr => wr.Versions.Any(v => v.IsActive) ? 0 : 1,
                    wr => wr.Versions
                        .Where(v => v.IsActive)
                        .Select(v => (DateOnly?)v.ValidFrom)
                        .FirstOrDefault(),
                    descending);
            case "createdat":
                return Order(query, wr => wr.CreatedAt, descending);
            case "name":
            default:
                return Order(query, wr => wr.Name, descending);
        }
    }

    private static IQueryable<WorkRate> Order<TKey>(
        IQueryable<WorkRate> query,
        Expression<Func<WorkRate, TKey>> keySelector,
        bool descending)
    {
        // ThenBy(Id) keeps paging stable when the sort key has duplicates.
        return descending
            ? query.OrderByDescending(keySelector).ThenBy(wr => wr.Id)
            : query.OrderBy(keySelector).ThenBy(wr => wr.Id);
    }

    /// <summary>
    /// Orders by <paramref name="keySelector"/> while pinning work rates without a value
    /// (<paramref name="missingFlagSelector"/> equal to 1) to the end of the list regardless of
    /// direction: PostgreSQL and the InMemory test provider disagree on where a plain
    /// <c>ORDER BY</c> puts nulls.
    /// </summary>
    private static IQueryable<WorkRate> OrderWithMissingLast<TKey>(
        IQueryable<WorkRate> query,
        Expression<Func<WorkRate, int>> missingFlagSelector,
        Expression<Func<WorkRate, TKey>> keySelector,
        bool descending)
    {
        IOrderedQueryable<WorkRate> ordered = query.OrderBy(missingFlagSelector);

        ordered = descending
            ? ordered.ThenByDescending(keySelector)
            : ordered.ThenBy(keySelector);

        return ordered.ThenBy(wr => wr.Id);
    }

    private sealed class StatusCountRow
    {
        public bool IsActive { get; set; }

        public int Count { get; set; }
    }
}
