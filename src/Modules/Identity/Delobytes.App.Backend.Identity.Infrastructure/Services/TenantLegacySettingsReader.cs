using Delobytes.App.Backend.Contracts.Tenancy;
using Delobytes.App.Backend.Identity.Domain.Entities;
using Delobytes.App.Backend.Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Delobytes.App.Backend.Identity.Infrastructure.Services;

/// <summary>
/// Reads all tenants and their legacy background job parallelism for the Billing backfill.
/// </summary>
public sealed class TenantLegacySettingsReader : ITenantLegacySettingsReader
{
    private readonly IdentityDbContext _context;

    public TenantLegacySettingsReader(IdentityDbContext context)
    {
        _context = context;
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<TenantLegacySettings>> GetPageAsync(
        Guid? afterTenantId,
        int pageSize,
        CancellationToken cancellationToken)
    {
        if (pageSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(pageSize), pageSize, "Page size must be positive.");
        }

        IQueryable<Tenant> query = _context.Tenants;

        if (afterTenantId.HasValue)
        {
            Guid cursor = afterTenantId.Value;
            query = query.Where(tenant => tenant.Id.CompareTo(cursor) > 0);
        }

        return await query
            .OrderBy(tenant => tenant.Id)
            .Take(pageSize)
            .Select(tenant => new TenantLegacySettings
            {
                TenantId = tenant.Id,
                MaxBackgroundJobsParallelism = tenant.MaxBackgroundJobsParallelism,
            })
            .ToListAsync(cancellationToken);
    }
}
