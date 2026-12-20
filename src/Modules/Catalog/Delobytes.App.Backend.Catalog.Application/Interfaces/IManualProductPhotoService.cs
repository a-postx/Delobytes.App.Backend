using Delobytes.App.Backend.Catalog.Domain.Entities;

namespace Delobytes.App.Backend.Catalog.Application.Interfaces;

/// <summary>
/// Manual operations on the canonical product gallery.
/// </summary>
public interface IManualProductPhotoService
{
    /// <summary>
    /// Adds an uploaded image to the product gallery as a new photo group with the next display
    /// order. The product is assumed to be tracked by the caller's persistence context.
    /// </summary>
    /// <param name="product">Tracked product that owns the gallery.</param>
    /// <param name="originalFileName">Name of the uploaded file.</param>
    /// <param name="content">Seekable stream with the uploaded file contents.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The created large-variant row.</returns>
    public Task<ProductPhoto> AddAsync(
        Product product,
        string originalFileName,
        Stream content,
        CancellationToken cancellationToken);

    /// <summary>
    /// Marks every live size variant of the photo group as removed and persists the change.
    /// </summary>
    /// <param name="product">Tracked product that owns the gallery.</param>
    /// <param name="groupId">Logical photo identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task RemoveAsync(Product product, Guid groupId, CancellationToken cancellationToken);

    /// <summary>
    /// Renumbers the live photo groups to the supplied order, one-based. The list must contain
    /// every live group exactly once.
    /// </summary>
    /// <param name="product">Tracked product that owns the gallery.</param>
    /// <param name="groupIds">Photo group identifiers in the new order.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task ReorderAsync(Product product, IReadOnlyList<Guid> groupIds, CancellationToken cancellationToken);
}
