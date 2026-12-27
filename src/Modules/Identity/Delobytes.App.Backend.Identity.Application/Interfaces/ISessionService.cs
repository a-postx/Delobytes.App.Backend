using Delobytes.App.Backend.Identity.Application.Models;

namespace Delobytes.App.Backend.Identity.Application.Interfaces;

/// <summary>
/// Creates, rotates, lists and revokes refresh-token sessions.
/// </summary>
public interface ISessionService
{
    /// <summary>
    /// Creates a new session with an initial refresh token.
    /// </summary>
    /// <param name="userId">Session owner.</param>
    /// <param name="tenantId">Active tenant, if any.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Created session and raw refresh token.</returns>
    public Task<IssuedSession> CreateAsync(Guid userId, Guid? tenantId, CancellationToken cancellationToken);

    /// <summary>
    /// Rotates a refresh token. Reuse of an already consumed token revokes the session unless the
    /// token was consumed by a concurrent request within the grace period.
    /// </summary>
    /// <param name="refreshToken">Raw refresh token from the cookie.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Rotation result with the new session state or the failure reason.</returns>
    public Task<SessionRotationResult> RotateAsync(string refreshToken, CancellationToken cancellationToken);

    /// <summary>
    /// Checks whether a session referenced by an access token is still active.
    /// </summary>
    /// <param name="sessionId">Session identifier from the access token.</param>
    /// <param name="userId">User identifier from the access token.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> when the session is active and belongs to the user.</returns>
    public Task<bool> IsActiveAsync(Guid sessionId, Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Returns the active session state used to validate an access token, including its active tenant.
    /// </summary>
    /// <param name="sessionId">Session identifier from the access token.</param>
    /// <param name="userId">User identifier from the access token.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The active session snapshot, or <see langword="null"/> when the session is not active.</returns>
    public Task<SessionValidationSnapshot?> GetActiveSnapshotAsync(
        Guid sessionId,
        Guid userId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Revokes the session owning the given refresh token.
    /// </summary>
    /// <param name="refreshToken">Raw refresh token from the cookie.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> when a session was revoked.</returns>
    public Task<bool> RevokeByRefreshTokenAsync(string refreshToken, CancellationToken cancellationToken);

    /// <summary>
    /// Revokes one session belonging to the user.
    /// </summary>
    /// <param name="userId">Session owner.</param>
    /// <param name="sessionId">Session identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> when the session was found and revoked.</returns>
    public Task<bool> RevokeAsync(Guid userId, Guid sessionId, CancellationToken cancellationToken);

    /// <summary>
    /// Revokes every active session of a user.
    /// </summary>
    /// <param name="userId">User identifier.</param>
    /// <param name="reason">Revocation reason.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of revoked sessions.</returns>
    public Task<int> RevokeAllForUserAsync(Guid userId, string reason, CancellationToken cancellationToken);

    /// <summary>
    /// Revokes every active session of a user bound to a tenant.
    /// </summary>
    /// <param name="userId">User identifier.</param>
    /// <param name="tenantId">Tenant identifier.</param>
    /// <param name="reason">Revocation reason.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of revoked sessions.</returns>
    public Task<int> RevokeAllForUserTenantAsync(
        Guid userId,
        Guid tenantId,
        string reason,
        CancellationToken cancellationToken);

    /// <summary>
    /// Updates the active tenant of a session.
    /// </summary>
    /// <param name="sessionId">Session identifier.</param>
    /// <param name="userId">Session owner.</param>
    /// <param name="tenantId">New active tenant.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> when the session was updated.</returns>
    public Task<bool> ChangeTenantAsync(
        Guid sessionId,
        Guid userId,
        Guid? tenantId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Returns active sessions of a user, most recently used first.
    /// </summary>
    /// <param name="userId">User identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Active sessions.</returns>
    public Task<IReadOnlyList<SessionInfo>> GetActiveAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Returns one page of active sessions of a user, most recently used first.
    /// </summary>
    /// <param name="userId">User identifier.</param>
    /// <param name="page">One-based page number.</param>
    /// <param name="pageSize">Page size, clamped to the supported maximum.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Requested page of active sessions.</returns>
    public Task<SessionPage> GetPageAsync(
        Guid userId,
        int page,
        int pageSize,
        CancellationToken cancellationToken);
}
