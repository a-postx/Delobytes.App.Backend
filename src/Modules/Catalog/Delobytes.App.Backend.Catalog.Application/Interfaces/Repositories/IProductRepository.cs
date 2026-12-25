using Delobytes.App.Backend.Catalog.Domain.Entities;

namespace Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;

public interface IProductRepository
{
    /// <summary>
    /// Loads the tracked product without its collections. Lifecycle transitions change scalar
    /// columns only and never read a collection.
    /// </summary>
    public Task<Product?> GetByIdAsync(Guid id, CancellationToken ct);

    /// <summary>
    /// Loads the tracked product with its barcodes and packing units, which the update command
    /// replaces. Photos and channel links are not part of the update and are not joined.
    /// </summary>
    public Task<Product?> GetWithBarcodesAndPackingUnitsByIdAsync(Guid id, CancellationToken ct);

    /// <summary>
    /// Loads the tracked product with its canonical photo gallery only. Photo commands read the
    /// status and mutate <see cref="Product.Photos"/>, so the rest of the card graph is not joined.
    /// </summary>
    public Task<Product?> GetWithPhotosByIdAsync(Guid id, CancellationToken ct);

    /// <summary>
    /// Loads the tracked product with its channel links. A deletion request only checks their
    /// presence and reads their identities; photos are not involved.
    /// </summary>
    public Task<Product?> GetWithChannelProductsByIdAsync(Guid id, CancellationToken ct);

    public void Add(Product product);

    public Task<int> SaveChangesAsync(CancellationToken ct);
}
