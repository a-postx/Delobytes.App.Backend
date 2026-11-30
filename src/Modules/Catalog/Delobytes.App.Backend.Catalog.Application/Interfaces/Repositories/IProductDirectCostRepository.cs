using Delobytes.App.Backend.Catalog.Domain.Entities;

namespace Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;

public interface IProductDirectCostRepository
{
    public Task<ProductDirectCost?> GetByIdAsync(Guid id, CancellationToken ct);

    /// <summary>
    /// Returns the version still in force, or null when the figure was withdrawn.
    /// </summary>
    public Task<ProductDirectCost?> GetOpenByProductIdAsync(Guid productId, CancellationToken ct);

    /// <summary>
    /// Returns every version of the product, newest first, so the client can draw the figure as a
    /// step chart without reading the cost snapshots.
    /// </summary>
    public Task<IReadOnlyList<ProductDirectCost>> GetHistoryByProductIdAsync(Guid productId, CancellationToken ct);

    /// <summary>
    /// Returns the version in force on <paramref name="asOf"/>, or null when the product had no
    /// single-figure cost on that date. A closed version keeps resolving for every date before its
    /// <c>ValidTo</c>, so historical cost calculations stay reproducible.
    /// </summary>
    public Task<ProductDirectCost?> GetEffectiveAtAsync(Guid productId, DateOnly asOf, CancellationToken ct);

    public void Add(ProductDirectCost cost);

    public Task<int> SaveChangesAsync(CancellationToken ct);
}
