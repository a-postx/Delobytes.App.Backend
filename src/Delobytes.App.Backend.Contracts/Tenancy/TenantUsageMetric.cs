namespace Delobytes.App.Backend.Contracts.Tenancy;

/// <summary>
/// Tenant-scoped usage metrics exposed to the billing layer.
/// </summary>
public enum TenantUsageMetric
{
    Connections = 1,
    Users = 2,
    Skus = 3,
    Orders = 4,
}
