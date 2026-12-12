using Delobytes.App.Backend.Catalog.Domain.Entities;

namespace Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;

public interface ISupplierRepository
{
    public Task<Supplier?> GetByIdAsync(Guid id, CancellationToken ct);

    /// <summary>
    /// Returns one page of suppliers together with the total count of matching rows.
    /// </summary>
    /// <param name="isActive">Status filter; null means "all statuses".</param>
    /// <param name="search">Free-text filter over the name and INN: trimmed, capped at 200
    /// characters and matched case-insensitively as a substring. Null, empty or whitespace-only
    /// means "no filter".</param>
    /// <param name="skip">Rows to skip; applied after filtering and ordering.</param>
    /// <param name="take">Rows to take; applied after filtering and ordering.</param>
    /// <param name="sortBy">Sort key resolved against a fixed whitelist (name, inn, createdAt);
    /// unknown keys fall back to name.</param>
    /// <param name="descending">True for descending order, false for ascending.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The unpaged total count and the requested slice of suppliers.</returns>
    public Task<(int TotalCount, IReadOnlyList<Supplier> Items)> GetPagedAsync(
        bool? isActive,
        string? search,
        int skip,
        int take,
        string? sortBy,
        bool descending,
        CancellationToken ct);

    /// <summary>
    /// Returns how many suppliers exist per status tab — active, inactive and the total across
    /// both — computed over the same search filter the list query was given.
    /// </summary>
    public Task<(int Active, int Inactive, int All)> GetStatusCountsAsync(CancellationToken ct, string? search = null);

    public void Add(Supplier supplier);

    public Task<int> SaveChangesAsync(CancellationToken ct);
}
