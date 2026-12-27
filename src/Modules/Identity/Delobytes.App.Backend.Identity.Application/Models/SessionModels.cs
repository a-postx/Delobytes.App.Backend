using Delobytes.App.Backend.Contracts.Authorization;

namespace Delobytes.App.Backend.Identity.Application.Models;

/// <summary>
/// Cached session state used to validate an access token without a database query.
/// </summary>
/// <param name="ExpiresAt">Current sliding expiry instant.</param>
/// <param name="AbsoluteExpiresAt">Fixed absolute expiry instant.</param>
/// <param name="TenantId">Active tenant of the session, if any.</param>
public sealed record SessionValidationSnapshot(
    DateTimeOffset ExpiresAt,
    DateTimeOffset AbsoluteExpiresAt,
    Guid? TenantId)
{
    /// <summary>
    /// Returns whether the session is still within both expiry boundaries.
    /// </summary>
    /// <param name="now">Current instant.</param>
    /// <returns><see langword="true"/> when the session has not expired.</returns>
    public bool IsActive(DateTimeOffset now)
    {
        return ExpiresAt > now && AbsoluteExpiresAt > now;
    }
}

/// <summary>
/// One page of active sessions of a user.
/// </summary>
/// <param name="Items">Sessions on this page.</param>
/// <param name="TotalCount">Total number of active sessions.</param>
/// <param name="Page">Requested one-based page number.</param>
/// <param name="PageSize">Effective page size.</param>
/// <param name="HasMore">Whether more sessions exist after this page.</param>
public sealed record SessionPage(
    IReadOnlyList<SessionInfo> Items,
    int TotalCount,
    int Page,
    int PageSize,
    bool HasMore);

/// <summary>
/// Session data exposed to the user-facing active sessions list.
/// </summary>
/// <param name="SessionId">Session identifier.</param>
/// <param name="CreatedAt">When the session was created.</param>
/// <param name="LastUsedAt">When the session last refreshed.</param>
/// <param name="ExpiresAt">Current sliding expiry.</param>
/// <param name="UserAgent">Client User-Agent captured at login.</param>
/// <param name="IpAddress">Client IP address captured at login.</param>
public sealed record SessionInfo(
    Guid SessionId,
    DateTimeOffset CreatedAt,
    DateTimeOffset LastUsedAt,
    DateTimeOffset ExpiresAt,
    string? UserAgent,
    string? IpAddress);

/// <summary>
/// Result of creating a new session.
/// </summary>
/// <param name="SessionId">Created session identifier.</param>
/// <param name="RefreshToken">Raw refresh token for the cookie.</param>
/// <param name="RefreshExpiresAt">Expiry instant of the refresh token and cookie.</param>
public sealed record IssuedSession(
    Guid SessionId,
    string RefreshToken,
    DateTimeOffset RefreshExpiresAt);

/// <summary>
/// Result of rotating a refresh token.
/// </summary>
/// <param name="SessionId">Session identifier.</param>
/// <param name="UserId">Session owner.</param>
/// <param name="TenantId">Active tenant of the session, if any.</param>
/// <param name="Role">Current role in the active tenant, if any.</param>
/// <param name="RefreshToken">New raw refresh token.</param>
/// <param name="RefreshExpiresAt">New sliding expiry.</param>
public sealed record RotatedSession(
    Guid SessionId,
    Guid UserId,
    Guid? TenantId,
    Role? Role,
    string RefreshToken,
    DateTimeOffset RefreshExpiresAt);

/// <summary>
/// Outcome of a refresh-token rotation attempt.
/// </summary>
public enum SessionRotationStatus
{
    /// <summary>
    /// The token was rotated and a new session state was produced.
    /// </summary>
    Rotated,

    /// <summary>
    /// The token is unknown, expired, revoked or was replayed after the grace period.
    /// </summary>
    Invalid,

    /// <summary>
    /// The token was just consumed by a concurrent request; the session stays active.
    /// </summary>
    ConcurrentRefresh,
}

/// <summary>
/// Result of rotating a refresh token.
/// </summary>
/// <param name="Status">Rotation outcome.</param>
/// <param name="Session">Rotated session when <paramref name="Status"/> is rotated; otherwise null.</param>
public sealed record SessionRotationResult(SessionRotationStatus Status, RotatedSession? Session)
{
    public static SessionRotationResult Invalid { get; } = new SessionRotationResult(
        SessionRotationStatus.Invalid,
        null);

    public static SessionRotationResult ConcurrentRefresh { get; } = new SessionRotationResult(
        SessionRotationStatus.ConcurrentRefresh,
        null);
}
