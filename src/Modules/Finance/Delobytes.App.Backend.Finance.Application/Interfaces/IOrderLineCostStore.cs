using Delobytes.App.Backend.Finance.Domain.Entities;

namespace Delobytes.App.Backend.Finance.Application.Interfaces;

/// <summary>
/// Persistence port of the production costs resolved by Catalog.
/// </summary>
public interface IOrderLineCostStore
{
    /// <summary>
    /// Loads the costs of <paramref name="orderLineIds"/>.
    /// </summary>
    /// <returns>The costs found.</returns>
    public Task<IReadOnlyList<OrderLineCost>> LoadAsync(
        IReadOnlyCollection<Guid> orderLineIds,
        CancellationToken cancellationToken);

    /// <summary>
    /// Stores the incoming costs only when they are newer than the stored ones. The comparison must
    /// be part of the write, not a read followed by a blind write: two consumers can resolve the same
    /// line concurrently, and a row version alone does not order them. An equal or older
    /// <c>ResolvedAt</c> must never overwrite the stored row.
    /// </summary>
    /// <param name="costs">Incoming cost results of one event; duplicate line identifiers are resolved to the newest result.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Identifiers of the rows actually written; omitted results were equal to or older than the stored row.</returns>
    public Task<IReadOnlyList<Guid>> UpsertNewerAsync(
        IReadOnlyCollection<OrderLineCost> costs,
        CancellationToken cancellationToken);
}
