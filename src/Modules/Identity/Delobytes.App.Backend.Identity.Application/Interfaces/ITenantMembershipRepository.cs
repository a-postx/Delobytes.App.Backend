using Delobytes.App.Backend.Identity.Domain.Entities;

namespace Delobytes.App.Backend.Identity.Application.Interfaces;

/// <summary>
/// Repository interface for TenantMembership aggregate.
/// </summary>
public interface ITenantMembershipRepository
{
    /// <summary>
    /// Returns true if an active membership for the given user exists.
    /// </summary>
    public Task<bool> ExistsForUserAsync(Guid userId, CancellationToken cancellationToken);

    public Task<int> CountActiveByUserAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Returns the number of active memberships in a tenant.
    /// </summary>
    public Task<int> CountActiveByTenantAsync(Guid tenantId, CancellationToken cancellationToken);

    /// <summary>
    /// Acquires the tenant-scoped transaction lock that serializes seat limit checks.
    /// </summary>
    public Task LockSeatQuotaAsync(Guid tenantId, CancellationToken cancellationToken);

    /// <summary>
    /// Returns all active memberships for a user in active tenants, including the related Tenant.
    /// </summary>
    public Task<IReadOnlyList<TenantMembership>> GetActiveByUserAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Finds an active membership in an active tenant by user and tenant identifiers.
    /// </summary>
    public Task<TenantMembership?> FindActiveByUserAndTenantAsync(Guid userId, Guid tenantId, CancellationToken cancellationToken);

    /// <summary>
    /// Returns the count of active administrators in a tenant.
    /// </summary>
    public Task<int> CountAdministratorsByTenantAsync(Guid tenantId, CancellationToken cancellationToken);

    /// <summary>
    /// Returns all active memberships for a tenant, including the related User.
    /// </summary>
    public Task<IReadOnlyList<TenantMembership>> GetActiveByTenantAsync(Guid tenantId, CancellationToken cancellationToken);

    public Task<TenantMembership?> FindByIdAsync(Guid membershipId, CancellationToken cancellationToken);

    public void Add(TenantMembership membership);

    public void Remove(TenantMembership membership);

    /// <summary>
    /// Persists all pending changes.
    /// </summary>
    public Task<int> SaveChangesAsync(CancellationToken cancellationToken);
}
