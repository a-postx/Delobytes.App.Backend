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

    public Task<Product?> GetWithPhotosByIdAsync(Guid id, CancellationToken ct)
    {
        // Tracked on purpose: photo commands append to or modify the gallery and rely on
        // SaveChanges. The other card collections are not needed and stay out of the tracker.
        return _context.Products
            .Include(p => p.Photos)
            .FirstOrDefaultAsync(p => p.Id == id, ct);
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

    public async Task<(int TotalCount, IReadOnlyList<ProductListRow> Items)> GetListPageAsync(
        ProductStatus? status,
        int? skip,
        int? take,
        string? sortBy,
        bool descending,
        CancellationToken ct,
        string? search = null,
        bool includeWorkRateCoverage = false)
    {
        IQueryable<Product> query = BuildListQuery(status, search);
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

        // A projection instead of the entity graph: the list renders the card and its links, and
        // nothing here is ever written back. Barcodes, packing units and the full gallery stay out,
        // and no entity reaches the change tracker.
        List<ProductListRow> rows = await ordered
            .Select(p => new ProductListRow
            {
                Id = p.Id,
                Code = p.Code,
                Sku = p.Sku,
                Name = p.Name,
                Description = p.Description,
                Status = p.Status,
                CreatedAt = p.CreatedAt,
                UpdatedAt = p.UpdatedAt,
                ArchivedAt = p.ArchivedAt,
                DeletionRequestedAt = p.DeletionRequestedAt,
                DeletedAt = p.DeletedAt,
            })
            .ToListAsync(ct);

        if (rows.Count == 0)
        {
            return (totalCount, rows);
        }

        await AttachChannelLinksAsync(rows, ct);
        await AttachThumbnailsAsync(rows, ct);

        if (includeWorkRateCoverage)
        {
            await AttachWorkRateCoverageAsync(rows, ct);
        }

        return (totalCount, rows);
    }

    /// <summary>
    /// Reads the link identities of the listed products in one statement. The links are attached
    /// per product here rather than joined into the page query: one collection join is affordable,
    /// but it would put a row multiplication behind the offset/limit of the page.
    /// </summary>
    private async Task AttachChannelLinksAsync(List<ProductListRow> rows, CancellationToken ct)
    {
        Guid[] productIds = rows.Select(row => row.Id).ToArray();

        List<ProductListChannelLinkRow> links = await _context.ChannelProducts
            .AsNoTracking()
            .Where(link => productIds.Contains(link.ProductId))
            .OrderBy(link => link.CreatedAt)
            .ThenBy(link => link.Id)
            .Select(link => new ProductListChannelLinkRow
            {
                ProductId = link.ProductId,
                ChannelId = link.ChannelId,
                ChannelName = link.Channel.Name,
                ChannelCode = link.Channel.Code,
                ExternalProductId = link.ExternalProductId,
                ExternalSku = link.ExternalSku,
                Name = link.Name,
                Description = link.Description,
                LastSyncedAt = link.LastSyncedAt,
                IsActive = link.IsActive,
                Status = link.Status,
                ExternalStatus = link.ExternalStatus,
            })
            .ToListAsync(ct);

        Dictionary<Guid, ProductListRow> rowsById = rows.ToDictionary(row => row.Id);

        foreach (ProductListChannelLinkRow link in links)
        {
            rowsById[link.ProductId].ChannelLinks.Add(link);
        }
    }

    /// <summary>
    /// Reads one thumbnail per listed product. The filter lives in SQL, so the original variants of
    /// the gallery are never materialised for the list; only the first thumbnail by display order is
    /// kept, because that is the single picture the row renders.
    /// </summary>
    private async Task AttachThumbnailsAsync(List<ProductListRow> rows, CancellationToken ct)
    {
        Guid[] productIds = rows.Select(row => row.Id).ToArray();

        List<ProductListPhotoRow> thumbnails = await _context.ProductPhotos
            .AsNoTracking()
            .Where(photo => productIds.Contains(photo.ProductId)
                && photo.Status == ProductPhotoStatus.Uploaded
                && photo.SizeVariant == ProductPhoto.ThumbnailSizeVariant)
            .OrderBy(photo => photo.ProductId)
            .ThenBy(photo => photo.DisplayOrder)
            .Select(photo => new ProductListPhotoRow
            {
                ProductId = photo.ProductId,
                Id = photo.Id,
                DisplayOrder = photo.DisplayOrder,
                SizeVariant = photo.SizeVariant,
                StorageKey = photo.StorageKey,
                Width = photo.Width,
                Height = photo.Height,
            })
            .ToListAsync(ct);

        Dictionary<Guid, ProductListRow> rowsById = rows.ToDictionary(row => row.Id);

        foreach (ProductListPhotoRow thumbnail in thumbnails)
        {
            ProductListRow row = rowsById[thumbnail.ProductId];

            row.Thumbnail ??= thumbnail;
        }
    }

    /// <summary>
    /// Answers the coverage flag for the listed products with a single keyed query instead of
    /// joining every work rate version into the page.
    /// </summary>
    private async Task AttachWorkRateCoverageAsync(List<ProductListRow> rows, CancellationToken ct)
    {
        Guid[] productIds = rows.Select(row => row.Id).ToArray();

        List<Guid> covered = await _context.ProductWorkRates
            .AsNoTracking()
            .Where(rate => productIds.Contains(rate.ProductId) && rate.Status == ProductWorkRateStatus.Active)
            .Select(rate => rate.ProductId)
            .Distinct()
            .ToListAsync(ct);

        HashSet<Guid> coveredIds = covered.ToHashSet();

        foreach (ProductListRow row in rows)
        {
            row.HasActiveWorkRate = coveredIds.Contains(row.Id);
        }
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

    private IQueryable<Product> BuildListQuery(ProductStatus? status, string? search)
    {
        // No includes: the list is projected, and its links and thumbnails are read by their own
        // keyed statements. The status filter and the search narrow the set before paging.
        IQueryable<Product> query = _context.Products.AsNoTracking();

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
