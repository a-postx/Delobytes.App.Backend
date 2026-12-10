using Delobytes.App.Backend.Catalog.Domain.Entities;

namespace Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;

public interface IComponentPriceRepository
{
    public Task<ComponentPrice?> GetActiveByComponentIdAsync(Guid componentId, CancellationToken ct);

    public Task<ComponentPrice?> GetLatestByComponentIdAsync(Guid componentId, CancellationToken ct);

    /// <summary>
    /// Returns the price version that was effective on <paramref name="asOf"/>: the latest version whose
    /// ValidFrom does not exceed the date. Deactivation is deliberately ignored, because a version
    /// replaced later was still the only effective one on an earlier date.
    /// </summary>
    /// <param name="componentId">Component to look up.</param>
    /// <param name="asOf">Date the price is resolved against.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The effective price version, or null when the component had no price by that date.</returns>
    public Task<ComponentPrice?> GetEffectiveAtAsync(Guid componentId, DateOnly asOf, CancellationToken ct);

    /// <summary>
    /// Resolves the effective price of every requested component with one read, applying the same
    /// rule as <see cref="GetEffectiveAtAsync(Guid, DateOnly, CancellationToken)"/>: the latest
    /// version whose ValidFrom does not exceed the date, deactivation ignored.
    /// </summary>
    /// <remarks>
    /// A composition is priced line by line, so a per-component lookup would issue one round trip
    /// per position. Callers that price a whole composition must use this overload.
    /// </remarks>
    /// <param name="componentIds">Components to resolve; duplicates are allowed.</param>
    /// <param name="asOf">Date the prices are resolved against.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The effective price of every component that had one by that date, by component id.</returns>
    public Task<IReadOnlyDictionary<Guid, ComponentPrice>> GetEffectiveAtAsync(
        IReadOnlyCollection<Guid> componentIds,
        DateOnly asOf,
        CancellationToken ct);

    public void Add(ComponentPrice price);

    public Task<int> SaveChangesAsync(CancellationToken ct);
}
