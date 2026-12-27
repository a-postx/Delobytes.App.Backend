namespace Delobytes.App.Backend.Contracts.Tenancy;

/// <summary>
/// Reads legal entity details of a tenant for billing documents.
/// </summary>
public interface ITenantBillingProfileProvider
{
    /// <summary>
    /// Returns the tenant legal entity details, or null when the tenant does not exist.
    /// </summary>
    /// <param name="tenantId">Tenant identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Billing profile or null.</returns>
    public Task<TenantBillingProfile?> GetAsync(Guid tenantId, CancellationToken cancellationToken);
}
