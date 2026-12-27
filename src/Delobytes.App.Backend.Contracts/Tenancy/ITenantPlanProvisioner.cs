namespace Delobytes.App.Backend.Contracts.Tenancy;

/// <summary>
/// Assigns the default plan to a newly created tenant.
/// </summary>
public interface ITenantPlanProvisioner
{
    /// <summary>
    /// Assigns the default plan to the given tenant if it has no plan yet.
    /// </summary>
    /// <param name="tenantId">Tenant identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task AssignDefaultPlanAsync(Guid tenantId, CancellationToken cancellationToken);
}
