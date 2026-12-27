using Delobytes.App.Backend.Contracts.Tenancy;
using Delobytes.App.Backend.Sales.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Delobytes.App.Backend.Sales.Infrastructure.Services;

/// <summary>
/// Counts orders placed in the usage period as the orders usage metric.
/// </summary>
public sealed class TenantOrdersUsageProvider : ITenantUsageProvider
{
    private readonly SalesDbContext _context;

    public TenantOrdersUsageProvider(SalesDbContext context)
    {
        _context = context;
    }

    /// <inheritdoc/>
    public TenantUsageMetric Metric => TenantUsageMetric.Orders;

    /// <inheritdoc/>
    public Task<long> GetUsageAsync(TenantUsagePeriod period, CancellationToken cancellationToken)
    {
        return _context.Orders
            .LongCountAsync(
                order => order.OrderDate >= period.FromUtc && order.OrderDate < period.ToUtc,
                cancellationToken);
    }
}
