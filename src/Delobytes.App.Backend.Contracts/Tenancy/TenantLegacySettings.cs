namespace Delobytes.App.Backend.Contracts.Tenancy;

/// <summary>
/// Legacy tenant settings that existed before plan-based entitlements.
/// </summary>
public sealed class TenantLegacySettings
{
    public Guid TenantId { get; init; }

    public int MaxBackgroundJobsParallelism { get; init; }
}
