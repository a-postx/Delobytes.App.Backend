using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Identity;
using Delobytes.App.Backend.Contracts.Observability;
using Delobytes.App.Backend.Identity.Application.Errors;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Application.Models;
using Delobytes.App.Backend.Identity.Application.Options;
using Delobytes.App.Backend.Identity.Domain;
using Delobytes.App.Backend.Identity.Domain.Entities;
using Microsoft.Extensions.Options;

namespace Delobytes.App.Backend.Identity.Application.Services;

/// <summary>
/// Default implementation of refresh-token sessions: creation, sliding expiry capped by the
/// absolute limit, rotation, reuse detection and revocation.
/// </summary>
public sealed class SessionService : ISessionService
{
    private const int DefaultPageSize = 20;
    private const int MaxPageSize = 100;

    private readonly ISessionRepository _sessionRepository;
    private readonly IUserRepository _userRepository;
    private readonly ITenantMembershipRepository _membershipRepository;
    private readonly IUserAuthorizationCache _authorizationCache;
    private readonly IUserTokenHasher _tokenHasher;
    private readonly ISessionMetadataProvider _metadataProvider;
    private readonly IIdentityTransactionFactory _transactionFactory;
    private readonly SessionOptions _options;
    private readonly TimeProvider _timeProvider;

    public SessionService(
        ISessionRepository sessionRepository,
        IUserRepository userRepository,
        ITenantMembershipRepository membershipRepository,
        IUserAuthorizationCache authorizationCache,
        IUserTokenHasher tokenHasher,
        ISessionMetadataProvider metadataProvider,
        IIdentityTransactionFactory transactionFactory,
        IOptions<SessionOptions> options,
        TimeProvider timeProvider)
    {
        _sessionRepository = sessionRepository;
        _userRepository = userRepository;
        _membershipRepository = membershipRepository;
        _authorizationCache = authorizationCache;
        _tokenHasher = tokenHasher;
        _metadataProvider = metadataProvider;
        _transactionFactory = transactionFactory;
        _options = options.Value;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    public async Task<IssuedSession> CreateAsync(Guid userId, Guid? tenantId, CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        DateTimeOffset windowStart = now - _options.NewSessionWindow;
        int maxActiveSessions = _options.EffectiveMaxActiveSessionsPerUser;
        int maxNewSessions = _options.EffectiveMaxNewSessionsPerUser;
        List<UserSession> revokedSessions = new List<UserSession>();

        await using IIdentityTransaction transaction = await _transactionFactory.BeginAsync(cancellationToken);
        try
        {
            await _sessionRepository.LockUserSessionCreationAsync(userId, cancellationToken);

            int sessionsInWindow = await _sessionRepository.CountActiveCreatedSinceAsync(
                userId,
                windowStart,
                now,
                cancellationToken);

            if (sessionsInWindow >= maxNewSessions)
            {
                DelobytesMetrics.RecordSessionCreationRejected("rate_limit");
                throw new AppException(IdentityErrorCodes.SessionRateLimited);
            }

            int activeCount = await _sessionRepository.CountActiveByUserAsync(userId, now, cancellationToken);
            int excessActive = activeCount - maxActiveSessions + 1;

            if (excessActive > 0)
            {
                IReadOnlyList<UserSession> oldestSessions = await _sessionRepository.GetOldestActiveByUserAsync(
                    userId,
                    now,
                    excessActive,
                    cancellationToken);

                foreach (UserSession oldest in oldestSessions)
                {
                    oldest.Revoke(now, "session_limit");
                }

                revokedSessions.AddRange(oldestSessions);
            }

            DateTimeOffset absoluteExpiresAt = now.Add(_options.AbsoluteLifetime);
            DateTimeOffset expiresAt = Min(now.Add(_options.SlidingLifetime), absoluteExpiresAt);
            string rawToken = _tokenHasher.Generate();
            SessionMetadata metadata = _metadataProvider.GetCurrent();

            UserSession session = new UserSession
            {
                Id = EntityId.New(),
                UserId = userId,
                TenantId = tenantId,
                CreatedAt = now,
                LastUsedAt = now,
                ExpiresAt = expiresAt,
                AbsoluteExpiresAt = absoluteExpiresAt,
                UserAgent = metadata.UserAgent,
                IpAddress = metadata.IpAddress,
            };

            _sessionRepository.AddSession(session);
            AddRefreshToken(session.Id, rawToken, now, expiresAt);

            await _sessionRepository.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            foreach (UserSession revoked in revokedSessions)
            {
                _authorizationCache.InvalidateSession(revoked.Id, userId);
            }

            DelobytesMetrics.RecordSessionCreated(revokedSessions.Count);

            return new IssuedSession(session.Id, rawToken, expiresAt);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    /// <inheritdoc/>
    public async Task<SessionRotationResult> RotateAsync(string refreshToken, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            return SessionRotationResult.Invalid;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        string tokenHash = _tokenHasher.Hash(refreshToken);

        await using IIdentityTransaction transaction = await _transactionFactory.BeginAsync(cancellationToken);
        try
        {
            SessionRotationResult result = await RotateCoreAsync(tokenHash, now, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return result;
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    /// <inheritdoc/>
    public async Task<bool> IsActiveAsync(Guid sessionId, Guid userId, CancellationToken cancellationToken)
    {
        return await GetActiveSnapshotAsync(sessionId, userId, cancellationToken) is not null;
    }

    /// <inheritdoc/>
    public async Task<SessionValidationSnapshot?> GetActiveSnapshotAsync(
        Guid sessionId,
        Guid userId,
        CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();

        if (_authorizationCache.TryGetSession(sessionId, userId, out SessionValidationSnapshot? cached))
        {
            return cached is not null && cached.IsActive(now) ? cached : null;
        }

        UserSession? session = await _sessionRepository.FindForValidationAsync(sessionId, cancellationToken);

        if (session is null || session.UserId != userId || !session.IsActive(now))
        {
            _authorizationCache.SetSession(sessionId, userId, null);
            return null;
        }

        SessionValidationSnapshot snapshot = new SessionValidationSnapshot(
            session.ExpiresAt,
            session.AbsoluteExpiresAt,
            session.TenantId);

        _authorizationCache.SetSession(sessionId, userId, snapshot);

        return snapshot;
    }

    /// <inheritdoc/>
    public async Task<bool> RevokeByRefreshTokenAsync(string refreshToken, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            return false;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        string tokenHash = _tokenHasher.Hash(refreshToken);
        UserRefreshToken? refresh = await _sessionRepository.FindRefreshTokenByHashAsync(tokenHash, cancellationToken);

        if (refresh is null)
        {
            return false;
        }

        if (refresh.Session.RevokedAt is null)
        {
            refresh.Session.Revoke(now, "logout");
            await _sessionRepository.SaveChangesAsync(cancellationToken);
        }

        _authorizationCache.InvalidateSession(refresh.Session.Id, refresh.Session.UserId);

        return true;
    }

    /// <inheritdoc/>
    public async Task<bool> RevokeAsync(Guid userId, Guid sessionId, CancellationToken cancellationToken)
    {
        UserSession? session = await _sessionRepository.FindByIdAsync(sessionId, cancellationToken);

        if (session is null || session.UserId != userId)
        {
            return false;
        }

        if (session.RevokedAt is null)
        {
            session.Revoke(_timeProvider.GetUtcNow(), "user_revoked");
            await _sessionRepository.SaveChangesAsync(cancellationToken);
        }

        _authorizationCache.InvalidateSession(session.Id, session.UserId);

        return true;
    }

    /// <inheritdoc/>
    public async Task<int> RevokeAllForUserAsync(Guid userId, string reason, CancellationToken cancellationToken)
    {
        int revoked = await _sessionRepository.RevokeAllForUserAsync(
            userId,
            _timeProvider.GetUtcNow(),
            reason,
            cancellationToken);

        _authorizationCache.InvalidateUserSessions(userId);
        return revoked;
    }

    /// <inheritdoc/>
    public async Task<int> RevokeAllForUserTenantAsync(
        Guid userId,
        Guid tenantId,
        string reason,
        CancellationToken cancellationToken)
    {
        int revoked = await _sessionRepository.RevokeAllForUserTenantAsync(
            userId,
            tenantId,
            _timeProvider.GetUtcNow(),
            reason,
            cancellationToken);

        // Session cache validation is tenant-agnostic, so the user's cached sessions are cleared.
        _authorizationCache.InvalidateUserSessions(userId);
        return revoked;
    }

    /// <inheritdoc/>
    public async Task<bool> ChangeTenantAsync(
        Guid sessionId,
        Guid userId,
        Guid? tenantId,
        CancellationToken cancellationToken)
    {
        UserSession? session = await _sessionRepository.FindByIdAsync(sessionId, cancellationToken);
        DateTimeOffset now = _timeProvider.GetUtcNow();

        if (session is null || session.UserId != userId || !session.IsActive(now))
        {
            return false;
        }

        session.ChangeTenant(tenantId);
        await _sessionRepository.SaveChangesAsync(cancellationToken);
        _authorizationCache.InvalidateSession(session.Id, session.UserId);

        return true;
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<SessionInfo>> GetActiveAsync(Guid userId, CancellationToken cancellationToken)
    {
        IReadOnlyList<UserSession> sessions = await _sessionRepository.GetActiveByUserAsync(
            userId,
            _timeProvider.GetUtcNow(),
            cancellationToken);

        return sessions.Select(MapSessionInfo).ToList();
    }

    /// <inheritdoc/>
    public async Task<SessionPage> GetPageAsync(
        Guid userId,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        int normalizedPage = page > 0 ? page : 1;
        int normalizedPageSize = pageSize > 0 ? Math.Min(pageSize, MaxPageSize) : DefaultPageSize;
        DateTimeOffset now = _timeProvider.GetUtcNow();
        int totalCount = await _sessionRepository.CountActiveByUserAsync(userId, now, cancellationToken);
        long skipLong = (long)(normalizedPage - 1) * normalizedPageSize;
        IReadOnlyList<UserSession> sessions = totalCount == 0 || skipLong >= totalCount
            ? Array.Empty<UserSession>()
            : await _sessionRepository.GetActivePageByUserAsync(
                userId,
                now,
                (int)Math.Min(skipLong, int.MaxValue),
                normalizedPageSize,
                cancellationToken);
        bool hasMore = (long)normalizedPage * normalizedPageSize < totalCount;

        return new SessionPage(
            sessions.Select(MapSessionInfo).ToList(),
            totalCount,
            normalizedPage,
            normalizedPageSize,
            hasMore);
    }

    private async Task<SessionRotationResult> RotateCoreAsync(
        string tokenHash,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        UserRefreshToken? refresh = await _sessionRepository.FindRefreshTokenByHashAsync(tokenHash, cancellationToken);

        if (refresh is null)
        {
            return SessionRotationResult.Invalid;
        }

        UserSession session = refresh.Session;

        if (refresh.IsConsumed)
        {
            return await HandleConsumedRefreshTokenAsync(refresh, session, now, cancellationToken);
        }

        if (!session.IsActive(now) || !refresh.IsActive(now))
        {
            return SessionRotationResult.Invalid;
        }

        if (!session.TenantId.HasValue)
        {
            // A setup session created before the user got a membership (for example on another
            // device) picks up the default active tenant so it does not stay stuck in onboarding.
            User? user = await _userRepository.FindByIdAsync(session.UserId, cancellationToken);

            if (user is not null)
            {
                IReadOnlyList<TenantMembership> memberships = await _membershipRepository
                    .GetActiveByUserAsync(session.UserId, cancellationToken);
                TenantMembership? defaultMembership = user.FindDefaultMembership(memberships);

                if (defaultMembership is not null)
                {
                    session.ChangeTenant(defaultMembership.TenantId);
                }
            }
        }

        UserAuthorizationSnapshot? snapshot = await _userRepository.FindAuthorizationSnapshotAsync(
            session.UserId,
            session.TenantId,
            cancellationToken);

        if (snapshot is null || !snapshot.UserIsActive)
        {
            session.Revoke(now, "user_inactive");
            await _sessionRepository.SaveChangesAsync(cancellationToken);
            _authorizationCache.InvalidateSession(session.Id, session.UserId);
            return SessionRotationResult.Invalid;
        }

        // Password changes revoke sessions in the same transaction; this check also stops a
        // legacy session that was created before TokensValidAfter but somehow escaped revocation.
        if (snapshot.TokensValidAfter.HasValue && session.CreatedAt < snapshot.TokensValidAfter.Value)
        {
            session.Revoke(now, "password_changed");
            await _sessionRepository.SaveChangesAsync(cancellationToken);
            _authorizationCache.InvalidateSession(session.Id, session.UserId);
            return SessionRotationResult.Invalid;
        }

        if (session.TenantId.HasValue
            && (!snapshot.MembershipIsActive || !snapshot.Role.HasValue || !snapshot.TenantIsActive))
        {
            session.Revoke(now, "membership_inactive");
            await _sessionRepository.SaveChangesAsync(cancellationToken);
            _authorizationCache.InvalidateSession(session.Id, session.UserId);
            return SessionRotationResult.Invalid;
        }

        bool consumed = await _sessionRepository.TryConsumeRefreshTokenAsync(refresh.Id, now, cancellationToken);

        if (!consumed)
        {
            DateTimeOffset? consumedAt = await _sessionRepository.GetRefreshTokenConsumedAtAsync(
                refresh.Id,
                cancellationToken);

            if (consumedAt.HasValue
                && now - consumedAt.Value <= _options.ConcurrentRefreshGrace
                && session.IsActive(now))
            {
                return SessionRotationResult.ConcurrentRefresh;
            }

            if (consumedAt.HasValue)
            {
                session.Revoke(now, "refresh_token_reuse");
                await _sessionRepository.SaveChangesAsync(cancellationToken);
                _authorizationCache.InvalidateSession(session.Id, session.UserId);
            }

            return SessionRotationResult.Invalid;
        }

        session.Touch(now, _options.SlidingLifetime);
        string newRawToken = _tokenHasher.Generate();
        AddRefreshToken(session.Id, newRawToken, now, session.ExpiresAt);
        await _sessionRepository.SaveChangesAsync(cancellationToken);
        _authorizationCache.InvalidateSession(session.Id, session.UserId);

        RotatedSession rotated = new RotatedSession(
            session.Id,
            session.UserId,
            session.TenantId,
            snapshot.Role,
            newRawToken,
            session.ExpiresAt);

        return new SessionRotationResult(SessionRotationStatus.Rotated, rotated);
    }

    private async Task<SessionRotationResult> HandleConsumedRefreshTokenAsync(
        UserRefreshToken refresh,
        UserSession session,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (refresh.ConsumedAt.HasValue
            && now - refresh.ConsumedAt.Value <= _options.ConcurrentRefreshGrace
            && session.IsActive(now))
        {
            return SessionRotationResult.ConcurrentRefresh;
        }

        session.Revoke(now, "refresh_token_reuse");
        await _sessionRepository.SaveChangesAsync(cancellationToken);
        _authorizationCache.InvalidateSession(session.Id, session.UserId);
        return SessionRotationResult.Invalid;
    }

    private void AddRefreshToken(Guid sessionId, string rawToken, DateTimeOffset now, DateTimeOffset expiresAt)
    {
        _sessionRepository.AddRefreshToken(new UserRefreshToken
        {
            Id = EntityId.New(),
            SessionId = sessionId,
            TokenHash = _tokenHasher.Hash(rawToken),
            CreatedAt = now,
            ExpiresAt = expiresAt,
        });
    }

    private static SessionInfo MapSessionInfo(UserSession session)
    {
        return new SessionInfo(
            session.Id,
            session.CreatedAt,
            session.LastUsedAt,
            session.ExpiresAt,
            session.UserAgent,
            session.IpAddress);
    }

    private static DateTimeOffset Min(DateTimeOffset left, DateTimeOffset right)
    {
        return left < right ? left : right;
    }
}
