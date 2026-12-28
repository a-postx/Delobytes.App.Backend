using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Contracts.Notifications;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Domain.Entities;

namespace Delobytes.App.Backend.Identity.Infrastructure.Services;

/// <summary>
/// Resolves the address for operational alerts: the first active administrator's email.
/// </summary>
public sealed class TenantAlertRecipientProvider : ITenantAlertRecipientProvider
{
    private readonly ITenantMembershipRepository _memberships;

    /// <param name="memberships">Membership repository.</param>
    public TenantAlertRecipientProvider(ITenantMembershipRepository memberships)
    {
        _memberships = memberships;
    }

    /// <inheritdoc/>
    public async Task<string?> GetAlertRecipientAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        IReadOnlyList<TenantMembership> memberships =
            await _memberships.GetActiveByTenantAsync(tenantId, cancellationToken);

        return memberships
            .Where(m => m.Role == Role.Administrator && !string.IsNullOrWhiteSpace(m.User?.Email))
            .OrderBy(m => m.CreatedAt)
            .Select(m => m.User.Email!.Trim())
            .FirstOrDefault();
    }
}
