using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Contracts.Tenancy;
using Delobytes.App.Backend.Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Delobytes.App.Backend.Identity.Infrastructure.Services;

/// <summary>
/// Counts active memberships of the current tenant as the users usage metric.
/// </summary>
public sealed class TenantUsersUsageProvider : ITenantUsageProvider
{
    private readonly IdentityDbContext _context;
    private readonly ITenantContext _tenantContext;

    public TenantUsersUsageProvider(IdentityDbContext context, ITenantContext tenantContext)
    {
        _context = context;
        _tenantContext = tenantContext;
    }

    /// <inheritdoc/>
    public TenantUsageMetric Metric => TenantUsageMetric.Users;

    /// <inheritdoc/>
    public Task<long> GetUsageAsync(TenantUsagePeriod period, CancellationToken cancellationToken)
    {
        Guid tenantId = _tenantContext.TenantId
            ?? throw new UnauthorizedAccessException("Пользователь не аутентифицирован.");

        return _context.TenantMemberships
            .LongCountAsync(membership => membership.TenantId == tenantId && membership.IsActive, cancellationToken);
    }
}
