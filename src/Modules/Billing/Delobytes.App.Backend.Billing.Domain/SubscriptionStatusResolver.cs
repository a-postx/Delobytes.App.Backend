using Delobytes.App.Backend.Contracts.Tenancy;

namespace Delobytes.App.Backend.Billing.Domain;

/// <summary>
/// Resolves the effective subscription status from the stored status and subscription dates.
/// </summary>
public static class SubscriptionStatusResolver
{
    /// <summary>
    /// Returns the effective status at the given instant. A manually suspended subscription stays
    /// suspended; an active paid period that ended becomes expired. Plans without a period end
    /// (free and legacy) stay active indefinitely.
    /// </summary>
    /// <param name="storedStatus">Persisted status value.</param>
    /// <param name="periodEnd">Paid period end instant, if any.</param>
    /// <param name="now">Current instant.</param>
    /// <returns>Effective status.</returns>
    public static TenantSubscriptionStatus Resolve(
        string storedStatus,
        DateTimeOffset? periodEnd,
        DateTimeOffset now)
    {
        if (!Enum.TryParse(storedStatus, ignoreCase: false, out TenantSubscriptionStatus status))
        {
            return TenantSubscriptionStatus.Suspended;
        }

        if (status == TenantSubscriptionStatus.Suspended)
        {
            return TenantSubscriptionStatus.Suspended;
        }

        if (status == TenantSubscriptionStatus.Active
            && periodEnd.HasValue
            && periodEnd.Value <= now)
        {
            return TenantSubscriptionStatus.Expired;
        }

        return status;
    }

    /// <summary>
    /// Formats the stored status value for persistence.
    /// </summary>
    /// <param name="status">Status to persist.</param>
    /// <returns>Stored status string.</returns>
    public static string ToStorage(TenantSubscriptionStatus status)
    {
        return status == TenantSubscriptionStatus.Expired
            ? nameof(TenantSubscriptionStatus.Active)
            : status.ToString();
    }
}
