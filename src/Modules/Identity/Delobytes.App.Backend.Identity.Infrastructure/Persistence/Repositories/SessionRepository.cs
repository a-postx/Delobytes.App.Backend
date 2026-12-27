using System.Security.Cryptography;
using System.Text;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Delobytes.App.Backend.Identity.Infrastructure.Persistence.Repositories;

/// <summary>
/// EF Core implementation of <see cref="ISessionRepository"/>.
/// </summary>
public class SessionRepository : ISessionRepository
{
    private const int CleanupBatchSize = 500;

    private readonly IdentityDbContext _context;

    /// <param name="context">Identity database context.</param>
    public SessionRepository(IdentityDbContext context)
    {
        _context = context;
    }

    /// <inheritdoc/>
    public async Task LockUserSessionCreationAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (!string.Equals(
                _context.Database.ProviderName,
                "Npgsql.EntityFrameworkCore.PostgreSQL",
                StringComparison.Ordinal))
        {
            return;
        }

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"identity-session-create:{userId:N}"));
        long lockKey = BitConverter.ToInt64(hash, 0);

        await _context.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock({lockKey})",
            cancellationToken);
    }

    /// <inheritdoc/>
    public Task<UserSession?> FindByIdAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        return _context.UserSessions.FirstOrDefaultAsync(session => session.Id == sessionId, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<UserSession?> FindForValidationAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        return _context.UserSessions
            .AsNoTracking()
            .FirstOrDefaultAsync(session => session.Id == sessionId, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<UserRefreshToken?> FindRefreshTokenByHashAsync(string tokenHash, CancellationToken cancellationToken)
    {
        return _context.UserRefreshTokens
            .Include(token => token.Session)
            .FirstOrDefaultAsync(token => token.TokenHash == tokenHash, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<bool> IsActiveAsync(
        Guid sessionId,
        Guid userId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        return _context.UserSessions
            .AsNoTracking()
            .AnyAsync(
                session => session.Id == sessionId
                    && session.UserId == userId
                    && session.RevokedAt == null
                    && session.ExpiresAt > now
                    && session.AbsoluteExpiresAt > now,
                cancellationToken);
    }

    /// <inheritdoc/>
    public Task<DateTimeOffset?> GetRefreshTokenConsumedAtAsync(Guid tokenId, CancellationToken cancellationToken)
    {
        return _context.UserRefreshTokens
            .AsNoTracking()
            .Where(token => token.Id == tokenId)
            .Select(token => token.ConsumedAt)
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<bool> TryConsumeRefreshTokenAsync(
        Guid tokenId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (_context.Database.IsRelational())
        {
            int affected = await _context.UserRefreshTokens
                .Where(token => token.Id == tokenId && token.ConsumedAt == null && token.ExpiresAt > now)
                .ExecuteUpdateAsync(setters => setters.SetProperty(token => token.ConsumedAt, now), cancellationToken);

            return affected == 1;
        }

        UserRefreshToken? token = await _context.UserRefreshTokens
            .FirstOrDefaultAsync(candidate => candidate.Id == tokenId, cancellationToken);

        if (token is null || !token.IsActive(now))
        {
            return false;
        }

        token.Consume(now);
        await _context.SaveChangesAsync(cancellationToken);

        return true;
    }

    /// <inheritdoc/>
    public void AddSession(UserSession session)
    {
        _context.UserSessions.Add(session);
    }

    /// <inheritdoc/>
    public void AddRefreshToken(UserRefreshToken token)
    {
        _context.UserRefreshTokens.Add(token);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<UserSession>> GetActiveByUserAsync(
        Guid userId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        return await _context.UserSessions
            .AsNoTracking()
            .Where(session => session.UserId == userId
                && session.RevokedAt == null
                && session.ExpiresAt > now
                && session.AbsoluteExpiresAt > now)
            .OrderByDescending(session => session.LastUsedAt)
            .ThenByDescending(session => session.Id)
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<UserSession>> GetActivePageByUserAsync(
        Guid userId,
        DateTimeOffset now,
        int skip,
        int take,
        CancellationToken cancellationToken)
    {
        return await _context.UserSessions
            .AsNoTracking()
            .Where(session => session.UserId == userId
                && session.RevokedAt == null
                && session.ExpiresAt > now
                && session.AbsoluteExpiresAt > now)
            .OrderByDescending(session => session.LastUsedAt)
            .ThenByDescending(session => session.Id)
            .Skip(skip)
            .Take(take)
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public Task<int> CountActiveByUserAsync(
        Guid userId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        return _context.UserSessions
            .AsNoTracking()
            .CountAsync(
                session => session.UserId == userId
                    && session.RevokedAt == null
                    && session.ExpiresAt > now
                    && session.AbsoluteExpiresAt > now,
                cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<UserSession>> GetOldestActiveByUserAsync(
        Guid userId,
        DateTimeOffset now,
        int count,
        CancellationToken cancellationToken)
    {
        return await _context.UserSessions
            .Where(session => session.UserId == userId
                && session.RevokedAt == null
                && session.ExpiresAt > now
                && session.AbsoluteExpiresAt > now)
            .OrderBy(session => session.LastUsedAt)
            .ThenBy(session => session.CreatedAt)
            .ThenBy(session => session.Id)
            .Take(count)
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public Task<int> CountActiveCreatedSinceAsync(
        Guid userId,
        DateTimeOffset since,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        return _context.UserSessions
            .AsNoTracking()
            .CountAsync(
                session => session.UserId == userId
                    && session.CreatedAt >= since
                    && session.RevokedAt == null
                    && session.ExpiresAt > now
                    && session.AbsoluteExpiresAt > now,
                cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<int> RevokeAllForUserAsync(
        Guid userId,
        DateTimeOffset now,
        string reason,
        CancellationToken cancellationToken)
    {
        if (_context.Database.IsRelational())
        {
            return await _context.UserSessions
                .Where(session => session.UserId == userId
                    && session.RevokedAt == null
                    && session.ExpiresAt > now
                    && session.AbsoluteExpiresAt > now)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(session => session.RevokedAt, now)
                        .SetProperty(session => session.RevokedReason, reason),
                    cancellationToken);
        }

        List<UserSession> sessions = await _context.UserSessions
            .Where(session => session.UserId == userId
                && session.RevokedAt == null
                && session.ExpiresAt > now
                && session.AbsoluteExpiresAt > now)
            .ToListAsync(cancellationToken);

        foreach (UserSession session in sessions)
        {
            session.Revoke(now, reason);
        }

        await _context.SaveChangesAsync(cancellationToken);

        return sessions.Count;
    }

    /// <inheritdoc/>
    public async Task<int> RevokeAllForUserTenantAsync(
        Guid userId,
        Guid tenantId,
        DateTimeOffset now,
        string reason,
        CancellationToken cancellationToken)
    {
        if (_context.Database.IsRelational())
        {
            return await _context.UserSessions
                .Where(session => session.UserId == userId
                    && session.TenantId == tenantId
                    && session.RevokedAt == null
                    && session.ExpiresAt > now
                    && session.AbsoluteExpiresAt > now)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(session => session.RevokedAt, now)
                        .SetProperty(session => session.RevokedReason, reason),
                    cancellationToken);
        }

        List<UserSession> sessions = await _context.UserSessions
            .Where(session => session.UserId == userId
                && session.TenantId == tenantId
                && session.RevokedAt == null
                && session.ExpiresAt > now
                && session.AbsoluteExpiresAt > now)
            .ToListAsync(cancellationToken);

        foreach (UserSession session in sessions)
        {
            session.Revoke(now, reason);
        }

        await _context.SaveChangesAsync(cancellationToken);

        return sessions.Count;
    }

    /// <inheritdoc/>
    public async Task<int> DeleteExpiredBeforeAsync(DateTimeOffset threshold, CancellationToken cancellationToken)
    {
        if (_context.Database.IsRelational())
        {
            int deleted = 0;

            while (true)
            {
                List<Guid> ids = await _context.UserSessions
                    .AsNoTracking()
                    .Where(session => session.ExpiresAt < threshold
                        || (session.RevokedAt != null && session.RevokedAt < threshold))
                    .OrderBy(session => session.Id)
                    .Select(session => session.Id)
                    .Take(CleanupBatchSize)
                    .ToListAsync(cancellationToken);

                if (ids.Count == 0)
                {
                    break;
                }

                deleted += await _context.UserSessions
                    .Where(session => ids.Contains(session.Id))
                    .ExecuteDeleteAsync(cancellationToken);
            }

            return deleted;
        }

        List<UserSession> expired = await _context.UserSessions
            .Where(session => session.ExpiresAt < threshold
                || (session.RevokedAt != null && session.RevokedAt < threshold))
            .ToListAsync(cancellationToken);

        _context.UserSessions.RemoveRange(expired);
        await _context.SaveChangesAsync(cancellationToken);

        return expired.Count;
    }

    /// <inheritdoc/>
    public async Task<int> DeleteRefreshTokensBeforeAsync(DateTimeOffset threshold, CancellationToken cancellationToken)
    {
        if (_context.Database.IsRelational())
        {
            int deleted = await DeleteRefreshTokensByConditionAsync(
                token => token.ExpiresAt < threshold,
                cancellationToken);
            deleted += await DeleteRefreshTokensByConditionAsync(
                token => token.ConsumedAt != null && token.ConsumedAt < threshold,
                cancellationToken);

            return deleted;
        }

        List<UserRefreshToken> stale = await _context.UserRefreshTokens
            .Where(token => token.ExpiresAt < threshold
                || (token.ConsumedAt != null && token.ConsumedAt < threshold))
            .ToListAsync(cancellationToken);

        _context.UserRefreshTokens.RemoveRange(stale);
        await _context.SaveChangesAsync(cancellationToken);

        return stale.Count;
    }

    private async Task<int> DeleteRefreshTokensByConditionAsync(
        System.Linq.Expressions.Expression<Func<UserRefreshToken, bool>> condition,
        CancellationToken cancellationToken)
    {
        int deleted = 0;

        while (true)
        {
            List<Guid> ids = await _context.UserRefreshTokens
                .AsNoTracking()
                .Where(condition)
                .OrderBy(token => token.Id)
                .Select(token => token.Id)
                .Take(CleanupBatchSize)
                .ToListAsync(cancellationToken);

            if (ids.Count == 0)
            {
                break;
            }

            deleted += await _context.UserRefreshTokens
                .Where(token => ids.Contains(token.Id))
                .ExecuteDeleteAsync(cancellationToken);
        }

        return deleted;
    }

    /// <inheritdoc/>
    public Task<int> SaveChangesAsync(CancellationToken cancellationToken)
    {
        return _context.SaveChangesAsync(cancellationToken);
    }
}
