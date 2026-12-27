using Delobytes.App.Backend.Billing.Domain.Entities;

namespace Delobytes.App.Backend.Billing.Application.Interfaces;

/// <summary>
/// Stores plan assignments and limit overrides, keyed explicitly by tenant identifier.
/// </summary>
/// <remarks>
/// Billing rows are system-owned and cross-tenant by nature: plan provisioning runs outside the
/// target tenant's request context (for example while a new tenant is being created). Isolation
/// is therefore enforced by the caller passing the tenant identifier explicitly, not by the
/// ambient tenant query filter.
/// </remarks>
public interface ITenantPlanStore
{
    /// <summary>
    /// Returns the tenant's plan assignment with its plan.
    /// </summary>
    /// <param name="tenantId">Tenant identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Assignment or null.</returns>
    public Task<TenantPlanAssignment?> FindAssignmentAsync(Guid tenantId, CancellationToken cancellationToken);

    /// <summary>
    /// Returns the tenant's limit override.
    /// </summary>
    /// <param name="tenantId">Tenant identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Override or null.</returns>
    public Task<TenantEntitlementOverride?> FindOverrideAsync(Guid tenantId, CancellationToken cancellationToken);

    public void AddAssignment(TenantPlanAssignment assignment);

    public void AddOverride(TenantEntitlementOverride entitlementOverride);

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken);
}
