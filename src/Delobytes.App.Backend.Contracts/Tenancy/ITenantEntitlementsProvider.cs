namespace Delobytes.App.Backend.Contracts.Tenancy;

/// <summary>
/// Resolves the effective plan limits of a tenant.
/// </summary>
public interface ITenantEntitlementsProvider
{
    /// <summary>
    /// Returns the plan and limits effective for the current tenant.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Effective tenant entitlements.</returns>
    public Task<TenantEntitlements> GetAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Returns the plan and limits effective for an explicitly specified tenant. Used by flows
    /// that act on behalf of a tenant other than the ambient one, such as invitation acceptance.
    /// </summary>
    /// <param name="tenantId">Tenant identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Effective tenant entitlements.</returns>
    public Task<TenantEntitlements> GetForTenantAsync(Guid tenantId, CancellationToken cancellationToken);
}
