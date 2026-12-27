using Delobytes.App.Backend.Identity.Application.Models;
using Delobytes.App.Backend.Identity.Domain.Entities;

namespace Delobytes.App.Backend.Identity.Application.Interfaces;

/// <summary>
/// Persistence operations for refresh-token sessions.
/// </summary>
public interface ISessionRepository
{
    /// <summary>
    /// Serializes session creation for one user within the current transaction when the provider supports it.
    /// </summary>
    /// <param name="userId">Session owner.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task LockUserSessionCreationAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Finds a session by identifier.
    /// </summary>
    /// <param name="sessionId">Session identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The session or <see langword="null"/>.</returns>
    public Task<UserSession?> FindByIdAsync(Guid sessionId, CancellationToken cancellationToken);

    /// <summary>
    /// Finds a session by identifier without tracking it for changes.
    /// </summary>
    /// <param name="sessionId">Session identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The session or <see langword="null"/>.</returns>
    public Task<UserSession?> FindForValidationAsync(Guid sessionId, CancellationToken cancellationToken);

    /// <summary>
    /// Finds a refresh token by its hash together with its session.
    /// </summary>
    /// <param name="tokenHash">Lower-case hex SHA-256 of the presented token.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The tracked refresh token or <see langword="null"/>.</returns>
    public Task<UserRefreshToken?> FindRefreshTokenByHashAsync(string tokenHash, CancellationToken cancellationToken);

    /// <summary>
    /// Atomically marks a refresh token consumed when it is still active.
    /// </summary>
    /// <param name="tokenId">Refresh token identifier.</param>
    /// <param name="now">Current instant.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> when this caller consumed the token.</returns>
    public Task<bool> TryConsumeRefreshTokenAsync(Guid tokenId, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// Checks whether a session is active and belongs to the user.
    /// </summary>
    /// <param name="sessionId">Session identifier.</param>
    /// <param name="userId">Expected session owner.</param>
    /// <param name="now">Current instant.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> when the session exists, belongs to the user and is active.</returns>
    public Task<bool> IsActiveAsync(
        Guid sessionId,
        Guid userId,
        DateTimeOffset now,
        CancellationToken cancellationToken);

    /// <summary>
    /// Reads the consumption instant of a refresh token without touching tracked entities.
    /// </summary>
    /// <param name="tokenId">Refresh token identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Consumption instant, or <see langword="null"/> when the token is absent or unconsumed.</returns>
    public Task<DateTimeOffset?> GetRefreshTokenConsumedAtAsync(Guid tokenId, CancellationToken cancellationToken);

    /// <summary>
    /// Adds a new session.
    /// </summary>
    /// <param name="session">Session to add.</param>
    public void AddSession(UserSession session);

    /// <summary>
    /// Adds a refresh token to a session.
    /// </summary>
    /// <param name="token">Refresh token to add.</param>
    public void AddRefreshToken(UserRefreshToken token);

    /// <summary>
    /// Returns active sessions of a user, most recently used first.
    /// </summary>
    /// <param name="userId">User identifier.</param>
    /// <param name="now">Current instant.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Active sessions.</returns>
    public Task<IReadOnlyList<UserSession>> GetActiveByUserAsync(
        Guid userId,
        DateTimeOffset now,
        CancellationToken cancellationToken);

    /// <summary>
    /// Returns one page of active sessions of a user, most recently used first.
    /// </summary>
    /// <param name="userId">User identifier.</param>
    /// <param name="now">Current instant.</param>
    /// <param name="skip">Number of sessions to skip.</param>
    /// <param name="take">Maximum number of sessions to return.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Active sessions on the requested page.</returns>
    public Task<IReadOnlyList<UserSession>> GetActivePageByUserAsync(
        Guid userId,
        DateTimeOffset now,
        int skip,
        int take,
        CancellationToken cancellationToken);

    /// <summary>
    /// Counts active sessions of a user.
    /// </summary>
    /// <param name="userId">User identifier.</param>
    /// <param name="now">Current instant.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of active sessions.</returns>
    public Task<int> CountActiveByUserAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// Returns the oldest active sessions of a user, least recently used first.
    /// </summary>
    /// <param name="userId">User identifier.</param>
    /// <param name="now">Current instant.</param>
    /// <param name="count">Maximum number of sessions to return.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Tracked sessions to revoke.</returns>
    public Task<IReadOnlyList<UserSession>> GetOldestActiveByUserAsync(
        Guid userId,
        DateTimeOffset now,
        int count,
        CancellationToken cancellationToken);

    /// <summary>
    /// Counts active sessions of a user created at or after the given instant.
    /// </summary>
    /// <param name="userId">User identifier.</param>
    /// <param name="since">Window start instant.</param>
    /// <param name="now">Current instant.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of active sessions created within the window.</returns>
    public Task<int> CountActiveCreatedSinceAsync(
        Guid userId,
        DateTimeOffset since,
        DateTimeOffset now,
        CancellationToken cancellationToken);

    /// <summary>
    /// Revokes all active sessions of a user.
    /// </summary>
    /// <param name="userId">User identifier.</param>
    /// <param name="now">Current instant.</param>
    /// <param name="reason">Revocation reason.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of revoked sessions.</returns>
    public Task<int> RevokeAllForUserAsync(
        Guid userId,
        DateTimeOffset now,
        string reason,
        CancellationToken cancellationToken);

    /// <summary>
    /// Revokes all active sessions of a user that are bound to a tenant.
    /// </summary>
    /// <param name="userId">User identifier.</param>
    /// <param name="tenantId">Tenant identifier.</param>
    /// <param name="now">Current instant.</param>
    /// <param name="reason">Revocation reason.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of revoked sessions.</returns>
    public Task<int> RevokeAllForUserTenantAsync(
        Guid userId,
        Guid tenantId,
        DateTimeOffset now,
        string reason,
        CancellationToken cancellationToken);

    /// <summary>
    /// Deletes sessions whose expiry or revocation happened before the threshold.
    /// </summary>
    /// <param name="threshold">Expiry and revocation cutoff.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of deleted sessions.</returns>
    public Task<int> DeleteExpiredBeforeAsync(DateTimeOffset threshold, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes expired refresh tokens and consumed refresh tokens older than the threshold.
    /// </summary>
    /// <param name="threshold">Expiry and consumption cutoff.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of deleted refresh tokens.</returns>
    public Task<int> DeleteRefreshTokensBeforeAsync(DateTimeOffset threshold, CancellationToken cancellationToken);

    /// <summary>
    /// Persists all pending changes.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of affected rows.</returns>
    public Task<int> SaveChangesAsync(CancellationToken cancellationToken);
}
