using Delobytes.App.Backend.Billing.Application.Interfaces;
using Delobytes.App.Backend.Billing.Domain.Entities;
using Delobytes.App.Backend.Billing.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Delobytes.App.Backend.Billing.Infrastructure.Persistence.Repositories;

/// <summary>
/// EF Core store of the current tenant's plan assignment and limit override.
/// </summary>
public sealed class TenantPlanStore : ITenantPlanStore
{
    private readonly BillingDbContext _context;

    public TenantPlanStore(BillingDbContext context)
    {
        _context = context;
    }

    /// <inheritdoc/>
    public Task<TenantPlanAssignment?> FindAssignmentAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        return _context.TenantPlanAssignments
            .Include(assignment => assignment.Plan)
            .FirstOrDefaultAsync(assignment => assignment.TenantId == tenantId, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<TenantEntitlementOverride?> FindOverrideAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        return _context.TenantEntitlementOverrides
            .FirstOrDefaultAsync(entitlementOverride => entitlementOverride.TenantId == tenantId, cancellationToken);
    }

    /// <inheritdoc/>
    public void AddAssignment(TenantPlanAssignment assignment)
    {
        _context.TenantPlanAssignments.Add(assignment);
    }

    /// <inheritdoc/>
    public void AddOverride(TenantEntitlementOverride entitlementOverride)
    {
        _context.TenantEntitlementOverrides.Add(entitlementOverride);
    }

    /// <inheritdoc/>
    public Task<int> SaveChangesAsync(CancellationToken cancellationToken)
    {
        return _context.SaveChangesAsync(cancellationToken);
    }
}
