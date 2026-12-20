using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Domain.Enums;

namespace Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;

public interface IProductRepository
{
    /// <summary>
    /// Loads the product card with its barcodes, packing units, photos and channel links, tracked by
    /// the context so a command handler can change it and persist the result.
    /// </summary>
    public Task<Product?> GetByIdAsync(Guid id, CancellationToken ct);

    /// <summary>
    /// Loads the tracked product with its canonical photo gallery only. Photo commands read the
    /// status and mutate <see cref="Product.Photos"/>, so the rest of the card graph is not joined.
    /// </summary>
    public Task<Product?> GetWithPhotosByIdAsync(Guid id, CancellationToken ct);

    /// <summary>
    /// Loads the same card graph as <see cref="GetByIdAsync"/> without tracking it. Query handlers
    /// use this overload: the change tracker and the identity map would copy a graph nobody writes
    /// back, and every collection of it is a join the caller only reads.
    /// </summary>
    public Task<Product?> GetReadOnlyByIdAsync(Guid id, CancellationToken ct);

    /// <summary>
    /// Reports whether the tenant holds this product. Callers that only guard a calculation must use
    /// this instead of loading the card: an existence check has no business joining five collections.
    /// </summary>
    public Task<bool> ExistsAsync(Guid id, CancellationToken ct);

    /// <summary>
    /// Loads the lifecycle columns of the product — status, deletion request and deletion moment —
    /// as a projection. Null means the product does not exist.
    /// </summary>
    public Task<ProductDeletionState?> GetDeletionStateAsync(Guid id, CancellationToken ct);

    /// <summary>
    /// Loads what the channels tab shows: the product's packing units, its channel links and the
    /// channel-owned barcodes and photos of each link. The card is read without tracking and its
    /// own gallery and canonical barcodes are not joined — the tab never renders them.
    /// </summary>
    public Task<Product?> GetWithChannelLinkDetailsAsync(Guid id, CancellationToken ct);

    public Task<Product?> GetWithChannelProductsByIdAsync(Guid id, CancellationToken ct);

    /// <summary>
    /// Returns one page of the product list together with the total count of matching rows. Rows are
    /// projected and read without tracking: the list renders a card, a thumbnail and the identities
    /// of the channel links, so it never materialises the product graph or its canonical barcodes.
    /// </summary>
    /// <param name="status">Status filter; null means "all statuses".</param>
    /// <param name="skip">Rows to skip; null or negative means none. Applied after ordering.</param>
    /// <param name="take">Rows to take; null means no limit. Applied after ordering.</param>
    /// <param name="sortBy">Sort key resolved against a fixed whitelist (name, code, sku, status,
    /// createdAt, updatedAt); unknown keys fall back to name. Sorting by updatedAt uses CreatedAt
    /// for products that have never been edited.</param>
    /// <param name="descending">True for descending order, false for ascending.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <param name="search">Free-text filter applied on top of <paramref name="status"/> with AND:
    /// a product matches when its code, its name or its SKU contains the term, case-insensitively.
    /// The term is trimmed and truncated to 200 characters; null, empty or whitespace-only means
    /// "no filter". Paging is applied after this filter, so the returned total count describes the
    /// filtered set.</param>
    /// <param name="includeWorkRateCoverage">When true, every returned row reports whether the
    /// product has an active work rate. Off by default: it costs one extra query for the page.</param>
    /// <returns>The unpaged total count and the requested slice of list rows.</returns>
    public Task<(int TotalCount, IReadOnlyList<ProductListRow> Items)> GetListPageAsync(
        ProductStatus? status,
        int? skip,
        int? take,
        string? sortBy,
        bool descending,
        CancellationToken ct,
        string? search = null,
        bool includeWorkRateCoverage = false);

    /// <summary>
    /// Returns how many products exist per status tab:
    /// Active, Archived and the total across all statuses.
    /// </summary>
    /// <param name="ct">Cancellation token.</param>
    /// <param name="search">The same free-text filter the list query was given, so the tab counters
    /// describe the current search result set instead of the whole catalog: a product is counted when
    /// its name or SKU contains the trimmed, 200-character-truncated term, case-insensitively. Null,
    /// empty or whitespace-only means "count everything".</param>
    public Task<(int Active, int Archived, int All)> GetStatusCountsAsync(CancellationToken ct, string? search = null);

    /// <summary>
    /// Reports whether the tenant already holds a product with this SKU. The unique index on
    /// (TenantId, Sku) stays the backstop; this check exists so a taken SKU becomes a domain error
    /// instead of a provider exception, and so the caller can pick another value.
    /// </summary>
    public Task<bool> SkuExistsAsync(string sku, CancellationToken ct);

    public void Add(Product product);

    public Task<int> SaveChangesAsync(CancellationToken ct);
}
