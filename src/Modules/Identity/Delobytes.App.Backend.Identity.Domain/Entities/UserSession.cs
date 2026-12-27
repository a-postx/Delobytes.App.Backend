namespace Delobytes.App.Backend.Identity.Domain.Entities;

/// <summary>
/// A long-lived user session backed by a rotating refresh token. The access JWT carries the
/// session identifier, while the refresh token stays in an HttpOnly cookie.
/// </summary>
public class UserSession
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    /// <summary>
    /// Gets or sets the tenant active in this session; null while the user has no tenant.
    /// </summary>
    public Guid? TenantId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset LastUsedAt { get; set; }

    /// <summary>
    /// Gets or sets the sliding expiry instant; never later than <see cref="AbsoluteExpiresAt"/>.
    /// </summary>
    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>
    /// Gets or sets the fixed hard limit of the session, independent of activity.
    /// </summary>
    public DateTimeOffset AbsoluteExpiresAt { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }

    public string? RevokedReason { get; set; }

    public string? UserAgent { get; set; }

    public string? IpAddress { get; set; }

    public User User { get; set; } = default!;

    public ICollection<UserRefreshToken> RefreshTokens { get; set; } = new List<UserRefreshToken>();

    /// <summary>
    /// Returns whether the session is neither revoked nor past either expiry boundary.
    /// </summary>
    /// <param name="now">Current instant.</param>
    /// <returns><see langword="true"/> when the session can still be refreshed.</returns>
    public bool IsActive(DateTimeOffset now)
    {
        return RevokedAt is null && ExpiresAt > now && AbsoluteExpiresAt > now;
    }

    /// <summary>
    /// Marks the session as revoked. The first revocation reason is kept.
    /// </summary>
    /// <param name="now">Current instant.</param>
    /// <param name="reason">Short reason code, for example <c>logout</c>.</param>
    public void Revoke(DateTimeOffset now, string reason)
    {
        if (RevokedAt is not null)
        {
            return;
        }

        RevokedAt = now;
        RevokedReason = reason;
    }

    /// <summary>
    /// Marks the session as used and extends its sliding expiry, capped by the absolute limit.
    /// </summary>
    /// <param name="now">Current instant.</param>
    /// <param name="slidingLifetime">Sliding window length.</param>
    public void Touch(DateTimeOffset now, TimeSpan slidingLifetime)
    {
        LastUsedAt = now;

        DateTimeOffset slidingExpiry = now.Add(slidingLifetime);
        ExpiresAt = slidingExpiry < AbsoluteExpiresAt ? slidingExpiry : AbsoluteExpiresAt;
    }

    /// <summary>
    /// Updates the active tenant associated with the session.
    /// </summary>
    /// <param name="tenantId">Tenant identifier, or null for a pre-tenant session.</param>
    public void ChangeTenant(Guid? tenantId)
    {
        TenantId = tenantId;
    }
}
