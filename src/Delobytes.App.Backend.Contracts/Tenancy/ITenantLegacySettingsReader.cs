namespace Delobytes.App.Backend.Contracts.Tenancy;

/// <summary>
/// Paged reader of legacy tenant settings, used once to seed legacy plan assignments.
/// </summary>
public interface ITenantLegacySettingsReader
{
    /// <summary>
    /// Returns the next page of all tenants ordered by identifier.
    /// </summary>
    /// <param name="afterTenantId">Cursor; returns tenants with a strictly greater identifier.</param>
    /// <param name="pageSize">Maximum page size.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Tenant legacy settings page.</returns>
    public Task<IReadOnlyList<TenantLegacySettings>> GetPageAsync(
        Guid? afterTenantId,
        int pageSize,
        CancellationToken cancellationToken);
}
