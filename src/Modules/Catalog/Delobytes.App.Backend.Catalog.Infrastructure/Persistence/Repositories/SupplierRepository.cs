using System.Linq.Expressions;
using Delobytes.App.Backend.Catalog.Application.Exceptions;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Contracts.Errors;
using Microsoft.EntityFrameworkCore;

namespace Delobytes.App.Backend.Catalog.Infrastructure.Persistence.Repositories;

public class SupplierRepository : ISupplierRepository
{
    private readonly CatalogDbContext _context;

    public SupplierRepository(CatalogDbContext context)
    {
        _context = context;
    }

    public Task<Supplier?> GetByIdAsync(Guid id, CancellationToken ct)
    {
        return _context.Suppliers.FirstOrDefaultAsync(s => s.Id == id, ct);
    }

    public async Task<(int TotalCount, IReadOnlyList<Supplier> Items)> GetPagedAsync(
        bool? isActive,
        string? search,
        int skip,
        int take,
        string? sortBy,
        bool descending,
        CancellationToken ct)
    {
        IQueryable<Supplier> query = BuildListQuery(isActive, search);
        int totalCount = await query.CountAsync(ct);
        IQueryable<Supplier> ordered = ApplyOrdering(query, sortBy, descending);

        List<Supplier> items = await ordered
            .Skip(skip)
            .Take(take)
            .ToListAsync(ct);

        return (totalCount, items);
    }

    public async Task<(int Active, int Inactive, int All)> GetStatusCountsAsync(CancellationToken ct, string? search = null)
    {
        // The counters describe the same searched set the list is showing, otherwise the tabs
        // advertise totals for suppliers the user cannot see under an active search.
        IQueryable<Supplier> query = ApplySearch(_context.Suppliers.AsNoTracking(), search);

        List<StatusCountRow> rows = await query
            .GroupBy(s => s.IsActive)
            .Select(g => new StatusCountRow { IsActive = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        int active = rows.Where(r => r.IsActive).Sum(r => r.Count);
        int inactive = rows.Where(r => !r.IsActive).Sum(r => r.Count);
        int all = rows.Sum(r => r.Count);

        return (active, inactive, all);
    }

    public void Add(Supplier supplier)
    {
        _context.Suppliers.Add(supplier);
    }

    public async Task<int> SaveChangesAsync(CancellationToken ct)
    {
        // Concurrency and unique-constraint violations surface as 409 with a domain code,
        // not as a raw DbUpdateException that middleware can only render as 500.
        return await _context.SaveChangesWithConflictTranslationAsync(ct);
    }

    private IQueryable<Supplier> BuildListQuery(bool? isActive, string? search)
    {
        IQueryable<Supplier> query = _context.Suppliers.AsNoTracking();

        if (isActive.HasValue)
        {
            bool filterActive = isActive.Value;
            query = query.Where(s => s.IsActive == filterActive);
        }

        return ApplySearch(query, search);
    }

    private static IQueryable<Supplier> ApplySearch(IQueryable<Supplier> query, string? search)
    {
        string? term = CatalogSearchTerm.Normalize(search);

        if (term is null)
        {
            return query;
        }

        // Case-insensitive substring match over the two fields a user identifies a supplier by:
        // the name and the INN. Lower-casing both sides stays translatable to SQL and keeps the
        // InMemory provider used by repository tests on the same path as PostgreSQL.
        string lowered = term.ToLowerInvariant();

        return query.Where(s =>
            s.Name.ToLower().Contains(lowered) ||
            s.Inn.Contains(lowered));
    }

    private static IQueryable<Supplier> ApplyOrdering(IQueryable<Supplier> query, string? sortBy, bool descending)
    {
        // Whitelist only: a client string never reaches EF.Property or an expression build.
        switch (sortBy?.ToLowerInvariant())
        {
            case "inn":
                return Order(query, s => s.Inn, descending);
            case "createdat":
                return Order(query, s => s.CreatedAt, descending);
            case "name":
            default:
                return Order(query, s => s.Name, descending);
        }
    }

    private static IQueryable<Supplier> Order<TKey>(
        IQueryable<Supplier> query,
        Expression<Func<Supplier, TKey>> keySelector,
        bool descending)
    {
        // ThenBy(Id) keeps paging stable when the sort key has duplicates.
        return descending
            ? query.OrderByDescending(keySelector).ThenBy(s => s.Id)
            : query.OrderBy(keySelector).ThenBy(s => s.Id);
    }

    private sealed class StatusCountRow
    {
        public bool IsActive { get; set; }

        public int Count { get; set; }
    }
}
