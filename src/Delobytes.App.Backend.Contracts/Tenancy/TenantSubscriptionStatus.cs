namespace Delobytes.App.Backend.Contracts.Tenancy;

/// <summary>
/// Subscription lifecycle state. <see cref="Expired"/> is computed from the paid period end and is
/// not persisted as a separate state.
/// </summary>
public enum TenantSubscriptionStatus
{
    Active = 1,
    Suspended = 2,
    Expired = 3,
}
