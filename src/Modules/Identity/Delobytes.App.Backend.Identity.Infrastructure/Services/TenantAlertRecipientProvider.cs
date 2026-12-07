using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Contracts.Notifications;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Domain.Entities;

namespace Delobytes.App.Backend.Identity.Infrastructure.Services;

/// <summary>
/// Resolves the tenant address for operational alerts: the tenant's contact email when it is set,
/// otherwise the first active administrator's address.
/// </summary>
public sealed class TenantAlertRecipientProvider : ITenantAlertRecipientProvider
{
    private readonly ITenantRepository _tenants;
    private readonly ITenantMembershipRepository _memberships;

    /// <summary>
    /// Initializes a new instance of the <see cref="TenantAlertRecipientProvider"/> class.
    /// </summary>
    /// <param name="tenants">Tenant repository.</param>
    /// <param name="memberships">Membership repository.</param>
    public TenantAlertRecipientProvider(
        ITenantRepository tenants,
        ITenantMembershipRepository memberships)
    {
        _tenants = tenants;
        _memberships = memberships;
    }

    /// <inheritdoc/>
    public async Task<string?> GetAlertRecipientAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        Tenant? tenant = await _tenants.FindByIdAsync(tenantId, cancellationToken);

        if (!string.IsNullOrWhiteSpace(tenant?.Email))
        {
            return tenant.Email.Trim();
        }

        IReadOnlyList<TenantMembership> memberships =
            await _memberships.GetActiveByTenantAsync(tenantId, cancellationToken);

        return memberships
            .Where(m => m.Role == Role.Administrator && !string.IsNullOrWhiteSpace(m.User?.Email))
            .OrderBy(m => m.CreatedAt)
            .Select(m => m.User.Email!.Trim())
            .FirstOrDefault();
    }
}
