namespace Delobytes.App.Backend.Contracts.Tenancy;

/// <summary>
/// Supplies the current usage value of one tenant metric.
/// </summary>
public interface ITenantUsageProvider
{
    /// <summary>
    /// Gets the metric supplied by this provider.
    /// </summary>
    public TenantUsageMetric Metric { get; }

    /// <summary>
    /// Returns the current usage value for the current tenant.
    /// </summary>
    /// <param name="period">Period for period-scoped metrics.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Usage value.</returns>
    public Task<long> GetUsageAsync(TenantUsagePeriod period, CancellationToken cancellationToken);
}
