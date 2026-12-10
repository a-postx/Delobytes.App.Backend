using System.Linq.Expressions;
using Delobytes.App.Backend.Catalog.Application.Exceptions;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Domain.Enums;
using Delobytes.App.Backend.Catalog.Infrastructure.Persistence;
using Delobytes.App.Backend.Contracts.Errors;
using Microsoft.EntityFrameworkCore;

namespace Delobytes.App.Backend.Catalog.Infrastructure.Persistence.Repositories;

public class ProductRepository : IProductRepository
{
    private readonly CatalogDbContext _context;

    public ProductRepository(CatalogDbContext context)
    {
        _context = context;
    }

    public Task<Product?> GetByIdAsync(Guid id, CancellationToken ct)
    {
        // Tracked on purpose: command handlers mutate the product and its collections and rely on
        // SaveChanges to persist them. AsSplitQuery is what keeps the six collections from being
        // multiplied into one cartesian row set: barcodes x packing units x photos x channel links
        // is exactly the shape that made this read expensive.
        return WithCardGraph(_context.Products.AsSplitQuery())
            .FirstOrDefaultAsync(p => p.Id == id, ct);
    }

    public Task<Product?> GetReadOnlyByIdAsync(Guid id, CancellationToken ct)
    {
        // The card is the widest read of the module and none of its callers writes back, so the
        // graph stays out of the change tracker instead of being materialised only to be discarded.
        return WithCardGraph(_context.Products.AsNoTracking().AsSplitQuery())
            .FirstOrDefaultAsync(p => p.Id == id, ct);
    }

    public Task<bool> ExistsAsync(Guid id, CancellationToken ct)
    {
        return _context.Products.AnyAsync(p => p.Id == id, ct);
    }

    public Task<ProductDeletionState?> GetDeletionStateAsync(Guid id, CancellationToken ct)
    {
        // A projection rather than the card: the deletion status is polled while a product waits for
        // the Sales-side orders check, and the poll only needs these three columns.
        return _context.Products
            .AsNoTracking()
            .Where(p => p.Id == id)
            .Select(p => new ProductDeletionState
            {
                ProductId = p.Id,
                Status = p.Status,
                DeletionRequestedAt = p.DeletionRequestedAt,
                DeletedAt = p.DeletedAt,
            })
            .FirstOrDefaultAsync(ct);
    }

    public Task<Product?> GetWithChannelProductsByIdAsync(Guid id, CancellationToken ct)
    {
        // Two collections on one query multiply their rows together; a split query reads each of
        // them with its own statement.
        return _context.Products
            .Include(p => p.ChannelProducts)
            .Include(p => p.Photos)
            .AsSplitQuery()
            .FirstOrDefaultAsync(p => p.Id == id, ct);
    }

    public Task<Product?> GetWithChannelLinkDetailsAsync(Guid id, CancellationToken ct)
    {
        // Only what the channels tab renders: the channel of each link, the barcodes and photos the
        // channel reported, and the packing units the link's dimensions are resolved from. The
        // product's own gallery and canonical barcodes stay out — the tab does not show them, and
        // joining them would double the graph for a read that is opened on demand.
        return _context.Products
            .AsNoTracking()
            .AsSplitQuery()
            .Include(p => p.PackingUnits)
            .Include(p => p.ChannelProducts).ThenInclude(cp => cp.Channel)
            .Include(p => p.ChannelProducts).ThenInclude(cp => cp.Barcodes)
            .Include(p => p.ChannelProducts).ThenInclude(cp => cp.Photos)
            .FirstOrDefaultAsync(p => p.Id == id, ct);
    }

    public async Task<IReadOnlyList<Product>> GetAllByStatusAsync(ProductStatus? status, CancellationToken ct)
    {
        return await BuildListQuery(status, null)
            .OrderBy(p => p.Name)
            .ThenBy(p => p.Id)
            .ToListAsync(ct);
    }

    public async Task<(int TotalCount, IReadOnlyList<Product> Items)> GetPagedAsync(
        ProductStatus? status,
        int? skip,
        int? take,
        string? sortBy,
        bool descending,
        CancellationToken ct,
        string? search = null,
        bool includeWorkRateCoverage = false)
    {
        IQueryable<Product> query = BuildListQuery(status, search, includeWorkRateCoverage);
        int totalCount = await query.CountAsync(ct);
        IQueryable<Product> ordered = ApplyOrdering(query, sortBy, descending);

        if (skip.HasValue)
        {
            ordered = ordered.Skip(skip.Value);
        }

        if (take.HasValue)
        {
            ordered = ordered.Take(take.Value);
        }

        // Three collection includes on one query would otherwise multiply the joined rows;
        // split queries issue one statement per collection and keep each page cheap.
        List<Product> items = await ordered.AsSplitQuery().ToListAsync(ct);
        return (totalCount, items);
    }

    public async Task<(int Active, int Archived, int All)> GetStatusCountsAsync(CancellationToken ct, string? search = null)
    {
        // The counters must be derived from the same filtered set the list is showing, otherwise
        // the tabs advertise totals for products the user cannot see under an active search.
        IQueryable<Product> query = ApplySearch(_context.Products.AsNoTracking(), search);

        // One grouped statement instead of three round trips; the tab counters only need
        // these two statuses plus the total.
        List<StatusCountRow> rows = await query
            .GroupBy(p => p.Status)
            .Select(g => new StatusCountRow { Status = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        int active = rows.Where(r => r.Status == ProductStatus.Active).Sum(r => r.Count);
        int archived = rows.Where(r => r.Status == ProductStatus.Archived).Sum(r => r.Count);
        int all = rows.Sum(r => r.Count);

        return (active, archived, all);
    }

    public async Task<bool> SkuExistsAsync(string sku, CancellationToken ct)
    {
        return await _context.Products.AnyAsync(p => p.Sku == sku, ct);
    }

    public void Add(Product product)
    {
        _context.Products.Add(product);
    }

    public async Task<int> SaveChangesAsync(CancellationToken ct)
    {
        // Concurrency and unique-constraint violations surface as 409 with a domain code,
        // not as a raw DbUpdateException that middleware can only render as 500.
        return await _context.SaveChangesWithConflictTranslationAsync(ct);
    }

    /// <summary>
    /// The include chain of one product card, shared by the tracked and the read-only overloads so
    /// the two can never drift into loading different graphs. The channel link is loaded up to its
    /// channel only: the barcodes and photos of the card are read by
    /// <see cref="GetWithChannelLinkDetailsAsync"/> when the channels tab opens.
    /// </summary>
    private static IQueryable<Product> WithCardGraph(IQueryable<Product> query)
    {
        return query
            .Include(p => p.Barcodes)
            .Include(p => p.PackingUnits)
            .Include(p => p.Photos)
            .Include(p => p.ChannelProducts).ThenInclude(cp => cp.Channel);
    }

    private IQueryable<Product> BuildListQuery(ProductStatus? status, string? search, bool includeWorkRateCoverage = false)
    {
        IQueryable<Product> query = _context.Products
            .Include(p => p.Barcodes)
            .Include(p => p.Photos)
            .Include(p => p.ChannelProducts).ThenInclude(cp => cp.Channel);

        // The coverage flag is projected in memory from the loaded collection, and the list view
        // is the only consumer that needs it -- loading the versions for everyone would add a
        // fourth collection include to every catalog request.
        if (includeWorkRateCoverage)
        {
            query = query.Include(p => p.ProductWorkRates);
        }

        // Null means "no filter": callers that build the full catalog view need every
        // status (active, archived, deletion states) to compute per-tab counters.
        if (status.HasValue)
        {
            ProductStatus filterStatus = status.Value;
            query = query.Where(p => p.Status == filterStatus);
        }

        return ApplySearch(query, search);
    }

    private static IQueryable<Product> ApplySearch(IQueryable<Product> query, string? search)
    {
        string? term = CatalogSearchTerm.Normalize(search);

        if (term is null)
        {
            return query;
        }

        // Case-insensitive substring match over the code, name and SKU. Lower-casing both sides
        // keeps this translatable to SQL while staying provider-agnostic: EF.Functions.ILike works
        // on PostgreSQL but throws on the InMemory provider the repository tests run against.
        string lowered = term.ToLowerInvariant();

        return query.Where(p => p.Code.ToLower().Contains(lowered)
            || p.Name.ToLower().Contains(lowered)
            || p.Sku.ToLower().Contains(lowered));
    }

    private static IQueryable<Product> ApplyOrdering(IQueryable<Product> query, string? sortBy, bool descending)
    {
        // Whitelist only: a client string never reaches EF.Property or an expression build.
        switch (sortBy?.ToLowerInvariant())
        {
            case "code":
                return Order(query, p => p.Code, descending);
            case "sku":
                return Order(query, p => p.Sku, descending);
            case "status":
                return Order(query, p => p.Status, descending);
            case "createdat":
                return Order(query, p => p.CreatedAt, descending);
            case "updatedat":
                // A product that was never edited has a null UpdatedAt, and the list view shows
                // its creation moment in the "Изменено" column. Order by that same effective
                // value, otherwise such rows would sort to one end regardless of their date.
                return Order(query, p => p.UpdatedAt ?? p.CreatedAt, descending);
            case "name":
            default:
                return Order(query, p => p.Name, descending);
        }
    }

    private static IQueryable<Product> Order<TKey>(
        IQueryable<Product> query,
        Expression<Func<Product, TKey>> keySelector,
        bool descending)
    {
        // ThenBy(Id) keeps paging stable when the sort key has duplicates.
        return descending
            ? query.OrderByDescending(keySelector).ThenBy(p => p.Id)
            : query.OrderBy(keySelector).ThenBy(p => p.Id);
    }

    private sealed class StatusCountRow
    {
        public ProductStatus Status { get; set; }

        public int Count { get; set; }
    }
}
