using Delobytes.App.Backend.Catalog.Domain.Entities;

namespace Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;

public interface IBomLineRepository
{
    public Task<BomLine?> GetByIdAsync(Guid id, CancellationToken ct);

    /// <summary>
    /// Returns the versions currently in force, that is those whose <c>ValidTo</c> is null.
    /// </summary>
    public Task<IReadOnlyList<BomLine>> GetOpenByProductIdAsync(Guid productId, CancellationToken ct);

    public Task<IReadOnlyList<BomLine>> GetHistoryByProductIdAsync(Guid productId, CancellationToken ct);

    /// <summary>
    /// Returns one version per component: the latest one whose <c>[ValidFrom, ValidTo)</c> interval
    /// covers <paramref name="asOf"/>. A component removed from the composition is absent from the
    /// result for every date from its <c>ValidTo</c> onwards.
    /// </summary>
    public Task<IReadOnlyList<BomLine>> GetEffectiveAtAsync(Guid productId, DateOnly asOf, CancellationToken ct);

    /// <summary>
    /// Returns whether any composition version is in force on <paramref name="asOf"/>. Used to detect
    /// a date on which both the composition and a single-figure cost apply, which must never happen
    /// and must not be resolved by silently preferring one of them.
    /// </summary>
    public Task<bool> ExistsEffectiveAtAsync(Guid productId, DateOnly asOf, CancellationToken ct);

    public Task<IReadOnlyList<Guid>> GetProductIdsByComponentIdAsync(Guid componentId, CancellationToken ct);

    /// <summary>
    /// Returns the products whose composition still includes the component, that is the open
    /// versions (<c>ValidTo</c> is null). Archived components stay in the composition, so this is
    /// what decides whether a component may leave the catalog at all.
    /// </summary>
    public Task<IReadOnlyList<ComponentUsage>> GetOpenUsageByComponentIdAsync(Guid componentId, CancellationToken ct);

    public void Add(BomLine line);

    public Task<int> SaveChangesAsync(CancellationToken ct);
}
