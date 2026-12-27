using Delobytes.App.Backend.Contracts.Tenancy;
using Delobytes.App.Backend.Integrations.Domain.Enums;
using Delobytes.App.Backend.Integrations.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Delobytes.App.Backend.Integrations.Infrastructure.Services;

/// <summary>
/// Counts connections of the current tenant that occupy a plan connection slot.
/// </summary>
public sealed class TenantConnectionsUsageProvider : ITenantUsageProvider
{
    private readonly IntegrationsDbContext _context;

    public TenantConnectionsUsageProvider(IntegrationsDbContext context)
    {
        _context = context;
    }

    /// <inheritdoc/>
    public TenantUsageMetric Metric => TenantUsageMetric.Connections;

    /// <inheritdoc/>
    public Task<long> GetUsageAsync(TenantUsagePeriod period, CancellationToken cancellationToken)
    {
        return _context.Connections
            .LongCountAsync(
                connection => connection.Status != ConnectionStatus.Failed,
                cancellationToken);
    }
}
