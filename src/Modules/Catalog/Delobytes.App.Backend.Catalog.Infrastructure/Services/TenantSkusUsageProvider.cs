using Delobytes.App.Backend.Catalog.Domain.Enums;
using Delobytes.App.Backend.Catalog.Infrastructure.Persistence;
using Delobytes.App.Backend.Contracts.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Delobytes.App.Backend.Catalog.Infrastructure.Services;

/// <summary>
/// Counts non-deleted products of the current tenant as the SKU usage metric.
/// </summary>
public sealed class TenantSkusUsageProvider : ITenantUsageProvider
{
    private readonly CatalogDbContext _context;

    public TenantSkusUsageProvider(CatalogDbContext context)
    {
        _context = context;
    }

    /// <inheritdoc/>
    public TenantUsageMetric Metric => TenantUsageMetric.Skus;

    /// <inheritdoc/>
    public Task<long> GetUsageAsync(TenantUsagePeriod period, CancellationToken cancellationToken)
    {
        return _context.Products
            .LongCountAsync(product => product.Status != ProductStatus.Deleted, cancellationToken);
    }
}
