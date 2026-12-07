namespace Delobytes.App.Backend.Contracts.Notifications;

/// <summary>
/// Resolves the address that receives operational alerts for a tenant.
/// </summary>
public interface ITenantAlertRecipientProvider
{
    /// <summary>
    /// Returns the tenant's contact email, or the email of an active administrator when the
    /// contact address is not set.
    /// </summary>
    /// <param name="tenantId">Tenant identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The recipient address, or null when no address can be resolved.</returns>
    public Task<string?> GetAlertRecipientAsync(Guid tenantId, CancellationToken cancellationToken);
}
