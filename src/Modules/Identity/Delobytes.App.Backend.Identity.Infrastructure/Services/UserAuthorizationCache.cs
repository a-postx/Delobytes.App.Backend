using System.Collections.Concurrent;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Application.Models;
using Delobytes.App.Backend.Identity.Application.Options;
using Microsoft.Extensions.Options;

namespace Delobytes.App.Backend.Identity.Infrastructure.Services;

/// <summary>
/// In-memory authorization cache with a configurable lifetime.
/// Invalidation is local to the instance; other instances keep their cached entry until it
/// expires, so membership and role changes can take up to the configured TTL to apply everywhere.
/// </summary>
internal sealed class UserAuthorizationCache : IUserAuthorizationCache
{
    internal const int SweepEveryWrites = 1024;

    private readonly ConcurrentDictionary<CacheKey, Entry> _entries = new();
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _lifetime;
    private int _writesSinceSweep;

    public UserAuthorizationCache(TimeProvider timeProvider, IOptions<IdentityOptions> options)
    {
        _timeProvider = timeProvider;

        int configuredSeconds = options.Value.AuthorizationCacheSeconds;
        int seconds = configuredSeconds > 0 ? configuredSeconds : IdentityOptions.DefaultAuthorizationCacheSeconds;
        _lifetime = TimeSpan.FromSeconds(seconds);
    }

    internal int EntryCount => _entries.Count;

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

    private readonly record struct CacheKey(Guid UserId, Guid? TenantId);

    private readonly record struct Entry(UserAuthorizationSnapshot? Snapshot, DateTimeOffset ExpiresAt);
}
