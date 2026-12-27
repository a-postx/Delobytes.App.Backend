using System.Collections.Concurrent;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Application.Models;
using Delobytes.App.Backend.Identity.Application.Options;
using Microsoft.Extensions.Options;

namespace Delobytes.App.Backend.Identity.Infrastructure.Services;

/// <summary>
/// In-memory authorization cache with a configurable lifetime.
/// Invalidation is local to the instance; other instances keep their cached entry until it
/// expires, so membership, role and session changes can take up to the configured TTL to apply
/// everywhere.
/// </summary>
internal sealed class UserAuthorizationCache : IUserAuthorizationCache
{
    internal const int SweepEveryWrites = 1024;

    private readonly ConcurrentDictionary<CacheKey, Entry> _entries = new();
    private readonly ConcurrentDictionary<SessionCacheKey, SessionEntry> _sessionEntries = new();
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _lifetime;
    private int _writesSinceSweep;
    private int _sessionWritesSinceSweep;

    public UserAuthorizationCache(TimeProvider timeProvider, IOptions<IdentityOptions> options)
    {
        _timeProvider = timeProvider;

        int configuredSeconds = options.Value.AuthorizationCacheSeconds;
        int seconds = configuredSeconds > 0 ? configuredSeconds : IdentityOptions.DefaultAuthorizationCacheSeconds;
        _lifetime = TimeSpan.FromSeconds(seconds);
    }

    internal int EntryCount => _entries.Count;

    internal int SessionEntryCount => _sessionEntries.Count;

    /// <inheritdoc/>
    public bool TryGet(Guid userId, Guid? tenantId, out UserAuthorizationSnapshot? snapshot)
    {
        CacheKey key = new CacheKey(userId, tenantId);

        if (_entries.TryGetValue(key, out Entry entry))
        {
            if (entry.ExpiresAt > _timeProvider.GetUtcNow())
            {
                snapshot = entry.Snapshot;
                return true;
            }

            _entries.TryRemove(key, out _);
        }

        snapshot = null;
        return false;
    }

    /// <inheritdoc/>
    public void Set(Guid userId, Guid? tenantId, UserAuthorizationSnapshot? snapshot)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        CacheKey key = new CacheKey(userId, tenantId);
        _entries[key] = new Entry(snapshot, now.Add(_lifetime));

        if ((Interlocked.Increment(ref _writesSinceSweep) & (SweepEveryWrites - 1)) == 0)
        {
            SweepExpired(now);
        }
    }

    /// <inheritdoc/>
    public void Invalidate(Guid userId, Guid? tenantId)
    {
        _entries.TryRemove(new CacheKey(userId, tenantId), out _);
    }

    /// <inheritdoc/>
    public void InvalidateUser(Guid userId)
    {
        foreach (KeyValuePair<CacheKey, Entry> entry in _entries)
        {
            if (entry.Key.UserId == userId)
            {
                _entries.TryRemove(entry.Key, out _);
            }
        }

        InvalidateUserSessions(userId);
    }

    /// <inheritdoc/>
    public bool TryGetSession(Guid sessionId, Guid userId, out SessionValidationSnapshot? snapshot)
    {
        SessionCacheKey key = new SessionCacheKey(sessionId, userId);

        if (_sessionEntries.TryGetValue(key, out SessionEntry entry))
        {
            if (entry.ExpiresAt > _timeProvider.GetUtcNow())
            {
                snapshot = entry.Snapshot;
                return true;
            }

            _sessionEntries.TryRemove(key, out _);
        }

        snapshot = null;
        return false;
    }

    /// <inheritdoc/>
    public void SetSession(Guid sessionId, Guid userId, SessionValidationSnapshot? snapshot)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        SessionCacheKey key = new SessionCacheKey(sessionId, userId);
        _sessionEntries[key] = new SessionEntry(snapshot, now.Add(_lifetime));

        if ((Interlocked.Increment(ref _sessionWritesSinceSweep) & (SweepEveryWrites - 1)) == 0)
        {
            SweepExpiredSessions(now);
        }
    }

    /// <inheritdoc/>
    public void InvalidateSession(Guid sessionId, Guid userId)
    {
        _sessionEntries.TryRemove(new SessionCacheKey(sessionId, userId), out _);
    }

    /// <inheritdoc/>
    public void InvalidateUserSessions(Guid userId)
    {
        foreach (KeyValuePair<SessionCacheKey, SessionEntry> entry in _sessionEntries)
        {
            if (entry.Key.UserId == userId)
            {
                _sessionEntries.TryRemove(entry.Key, out _);
            }
        }
    }

    private void SweepExpired(DateTimeOffset now)
    {
        foreach (KeyValuePair<CacheKey, Entry> entry in _entries)
        {
            if (entry.Value.ExpiresAt <= now)
            {
                _entries.TryRemove(entry.Key, out _);
            }
        }
    }

    private void SweepExpiredSessions(DateTimeOffset now)
    {
        foreach (KeyValuePair<SessionCacheKey, SessionEntry> entry in _sessionEntries)
        {
            if (entry.Value.ExpiresAt <= now)
            {
                _sessionEntries.TryRemove(entry.Key, out _);
            }
        }
    }

    private readonly record struct CacheKey(Guid UserId, Guid? TenantId);

    private readonly record struct Entry(UserAuthorizationSnapshot? Snapshot, DateTimeOffset ExpiresAt);

    private readonly record struct SessionCacheKey(Guid SessionId, Guid UserId);

    private readonly record struct SessionEntry(SessionValidationSnapshot? Snapshot, DateTimeOffset ExpiresAt);
}
