namespace Delobytes.App.Backend.Contracts.Tenancy;

/// <summary>
/// Half-open UTC period used for period-based usage metrics.
/// </summary>
/// <param name="FromUtc">Inclusive period start.</param>
/// <param name="ToUtc">Exclusive period end.</param>
public readonly record struct TenantUsagePeriod(DateTimeOffset FromUtc, DateTimeOffset ToUtc);
