namespace Delobytes.App.Backend.Contracts.Tenancy;

/// <summary>
/// Effective plan limits of a tenant. A <c>null</c> volume limit means unlimited.
/// </summary>
public sealed class TenantEntitlements
{
    public Guid TenantId { get; init; }

    public string PlanCode { get; init; } = default!;

    public string PlanName { get; init; } = default!;

    public bool PlanIsPublic { get; init; }

    public string AssignmentSource { get; init; } = default!;

    public DateTimeOffset AssignedAt { get; init; }

    public int? MaxConnections { get; init; }

    public int? MaxUsers { get; init; }

    public int? MaxSkus { get; init; }

    public int? MaxOrdersPerPeriod { get; init; }

    public int MaxBackgroundJobsParallelism { get; init; }
}
