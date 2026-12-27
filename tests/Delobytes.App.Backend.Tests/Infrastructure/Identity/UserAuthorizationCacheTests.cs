using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Application.Models;
using Delobytes.App.Backend.Identity.Application.Options;
using Delobytes.App.Backend.Identity.Infrastructure.Services;
using FluentAssertions;
using Microsoft.Extensions.Options;

namespace Delobytes.App.Backend.Tests.Infrastructure.Identity;

/// <summary>
/// Tests for the in-memory authorization cache used during JWT validation.
/// </summary>
public class UserAuthorizationCacheTests
{
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 11, 23, 12, 0, 0, TimeSpan.Zero);

    private readonly MutableTimeProvider _timeProvider = new MutableTimeProvider { UtcNow = Now };
    private readonly UserAuthorizationCache _cache;

    public UserAuthorizationCacheTests()
    {
        IOptions<IdentityOptions> options = Microsoft.Extensions.Options.Options.Create(new IdentityOptions
        {
            AuthorizationCacheSeconds = 60,
        });

        _cache = new UserAuthorizationCache(_timeProvider, options);
    }

    [Fact]
    public void TryGet_AfterSet_ReturnsCachedSnapshot()
    {
        Guid userId = Guid.NewGuid();
        Guid tenantId = Guid.NewGuid();
        UserAuthorizationSnapshot snapshot = Snapshot(Role.Administrator);

        _cache.Set(userId, tenantId, snapshot);

        _cache.TryGet(userId, tenantId, out UserAuthorizationSnapshot? cached).Should().BeTrue();
        cached.Should().Be(snapshot);
    }

    [Fact]
    public void TryGet_DifferentTenants_AreCachedIndependently()
    {
        Guid userId = Guid.NewGuid();
        Guid tenantA = Guid.NewGuid();
        Guid tenantB = Guid.NewGuid();
        UserAuthorizationSnapshot admin = Snapshot(Role.Administrator);
        UserAuthorizationSnapshot manager = Snapshot(Role.Manager);

        _cache.Set(userId, tenantA, admin);
        _cache.Set(userId, tenantB, manager);

        _cache.TryGet(userId, tenantA, out UserAuthorizationSnapshot? cachedA);
        _cache.TryGet(userId, tenantB, out UserAuthorizationSnapshot? cachedB);

        cachedA.Should().Be(admin);
        cachedB.Should().Be(manager);
    }

    [Fact]
    public void TryGet_AfterLifetime_ReturnsFalse()
    {
        Guid userId = Guid.NewGuid();
        Guid tenantId = Guid.NewGuid();
        _cache.Set(userId, tenantId, Snapshot(Role.Manager));

        _timeProvider.UtcNow = Now.AddSeconds(61);

        _cache.TryGet(userId, tenantId, out _).Should().BeFalse();
    }

    [Fact]
    public void Invalidate_RemovesOnlyTheRequestedTenant()
    {
        Guid userId = Guid.NewGuid();
        Guid tenantA = Guid.NewGuid();
        Guid tenantB = Guid.NewGuid();
        _cache.Set(userId, tenantA, Snapshot(Role.Administrator));
        _cache.Set(userId, tenantB, Snapshot(Role.Manager));

        _cache.Invalidate(userId, tenantA);

        _cache.TryGet(userId, tenantA, out _).Should().BeFalse();
        _cache.TryGet(userId, tenantB, out _).Should().BeTrue();
    }

    [Fact]
    public void InvalidateUser_RemovesAllTenantsForThatUserOnly()
    {
        Guid userId = Guid.NewGuid();
        Guid otherUserId = Guid.NewGuid();
        Guid tenantA = Guid.NewGuid();
        Guid tenantB = Guid.NewGuid();
        _cache.Set(userId, tenantA, Snapshot(Role.Administrator));
        _cache.Set(userId, tenantB, Snapshot(Role.Manager));
        _cache.Set(otherUserId, tenantA, Snapshot(Role.Manager));

        _cache.InvalidateUser(userId);

        _cache.TryGet(userId, tenantA, out _).Should().BeFalse();
        _cache.TryGet(userId, tenantB, out _).Should().BeFalse();
        _cache.TryGet(otherUserId, tenantA, out _).Should().BeTrue();
    }

    [Fact]
    public void TryGet_AfterCachingNullUser_ReturnsTrueWithNull()
    {
        Guid missingUserId = Guid.NewGuid();

        _cache.Set(missingUserId, null, null);

        _cache.TryGet(missingUserId, null, out UserAuthorizationSnapshot? cached).Should().BeTrue();
        cached.Should().BeNull();
    }

    [Fact]
    public void Session_TryGetAfterSet_ReturnsCachedSnapshot()
    {
        Guid sessionId = Guid.NewGuid();
        Guid userId = Guid.NewGuid();
        SessionValidationSnapshot snapshot = new SessionValidationSnapshot(
            Now.AddDays(30),
            Now.AddDays(180),
            null);

        _cache.SetSession(sessionId, userId, snapshot);

        _cache.TryGetSession(sessionId, userId, out SessionValidationSnapshot? cached).Should().BeTrue();
        cached.Should().Be(snapshot);
        _cache.SessionEntryCount.Should().Be(1);
    }

    [Fact]
    public void Session_TryGetAfterLifetime_ReturnsFalse()
    {
        Guid sessionId = Guid.NewGuid();
        Guid userId = Guid.NewGuid();
        _cache.SetSession(
            sessionId,
            userId,
            new SessionValidationSnapshot(Now.AddDays(30), Now.AddDays(180), null));

        _timeProvider.UtcNow = Now.AddSeconds(61);

        _cache.TryGetSession(sessionId, userId, out _).Should().BeFalse();
    }

    [Fact]
    public void InvalidateSession_RemovesOnlyRequestedSession()
    {
        Guid firstSessionId = Guid.NewGuid();
        Guid secondSessionId = Guid.NewGuid();
        Guid userId = Guid.NewGuid();
        SessionValidationSnapshot snapshot = new SessionValidationSnapshot(
            Now.AddDays(30),
            Now.AddDays(180),
            null);

        _cache.SetSession(firstSessionId, userId, snapshot);
        _cache.SetSession(secondSessionId, userId, snapshot);

        _cache.InvalidateSession(firstSessionId, userId);

        _cache.TryGetSession(firstSessionId, userId, out _).Should().BeFalse();
        _cache.TryGetSession(secondSessionId, userId, out _).Should().BeTrue();
    }

    [Fact]
    public void InvalidateUserSessions_RemovesOnlyThatUsersSessions()
    {
        Guid userId = Guid.NewGuid();
        Guid otherUserId = Guid.NewGuid();
        Guid userSessionId = Guid.NewGuid();
        Guid otherSessionId = Guid.NewGuid();
        SessionValidationSnapshot snapshot = new SessionValidationSnapshot(
            Now.AddDays(30),
            Now.AddDays(180),
            null);

        _cache.SetSession(userSessionId, userId, snapshot);
        _cache.SetSession(otherSessionId, otherUserId, snapshot);

        _cache.InvalidateUserSessions(userId);

        _cache.TryGetSession(userSessionId, userId, out _).Should().BeFalse();
        _cache.TryGetSession(otherSessionId, otherUserId, out _).Should().BeTrue();
    }

    [Fact]
    public void InvalidateUser_RemovesAuthorizationAndSessionEntries()
    {
        Guid userId = Guid.NewGuid();
        Guid tenantId = Guid.NewGuid();
        Guid sessionId = Guid.NewGuid();
        SessionValidationSnapshot snapshot = new SessionValidationSnapshot(
            Now.AddDays(30),
            Now.AddDays(180),
            null);

        _cache.Set(userId, tenantId, Snapshot(Role.Administrator));
        _cache.SetSession(sessionId, userId, snapshot);

        _cache.InvalidateUser(userId);

        _cache.TryGet(userId, tenantId, out _).Should().BeFalse();
        _cache.TryGetSession(sessionId, userId, out _).Should().BeFalse();
    }

    [Fact]
    public void Set_AfterLifetimeAndSweepInterval_EvictsExpiredEntries()
    {
        Guid expiredUserId = Guid.NewGuid();
        Guid expiredTenantId = Guid.NewGuid();
        _cache.Set(expiredUserId, expiredTenantId, Snapshot(Role.Manager));
        _cache.Set(Guid.NewGuid(), Guid.NewGuid(), Snapshot(Role.Manager));
        _cache.EntryCount.Should().Be(2);

        _timeProvider.UtcNow = Now.AddMinutes(2);

        for (int i = 0; i < UserAuthorizationCache.SweepEveryWrites; i++)
        {
            _cache.Set(Guid.NewGuid(), Guid.NewGuid(), Snapshot(Role.Administrator));
        }

        _cache.EntryCount.Should().Be(
            UserAuthorizationCache.SweepEveryWrites,
            "expired entries must be evicted without waiting for their keys to be read again");
        _cache.TryGet(expiredUserId, expiredTenantId, out _).Should().BeFalse();
    }

    [Fact]
    public void InvalidateOnOneCacheInstance_DoesNotAffectAnotherInstanceUntilLifetimeExpires()
    {
        // Two cache instances model two application instances in a multi-instance deployment.
        IOptions<IdentityOptions> options = Microsoft.Extensions.Options.Options.Create(new IdentityOptions
        {
            AuthorizationCacheSeconds = 60,
        });
        UserAuthorizationCache first = new UserAuthorizationCache(_timeProvider, options);
        UserAuthorizationCache second = new UserAuthorizationCache(_timeProvider, options);
        Guid userId = Guid.NewGuid();
        Guid tenantId = Guid.NewGuid();
        Guid sessionId = Guid.NewGuid();
        UserAuthorizationSnapshot authorization = Snapshot(Role.Administrator);
        SessionValidationSnapshot session = new SessionValidationSnapshot(Now.AddDays(30), Now.AddDays(180), null);

        first.Set(userId, tenantId, authorization);
        first.SetSession(sessionId, userId, session);
        second.Set(userId, tenantId, authorization);
        second.SetSession(sessionId, userId, session);

        // Invalidation is local: the other instance keeps its entry until the TTL expires.
        first.InvalidateUser(userId);

        first.TryGet(userId, tenantId, out _).Should().BeFalse();
        first.TryGetSession(sessionId, userId, out _).Should().BeFalse();
        second.TryGet(userId, tenantId, out UserAuthorizationSnapshot? cachedAuthorization).Should().BeTrue();
        cachedAuthorization.Should().Be(authorization);
        second.TryGetSession(sessionId, userId, out SessionValidationSnapshot? cachedSession).Should().BeTrue();
        cachedSession.Should().Be(session);

        _timeProvider.UtcNow = Now.AddSeconds(61);

        second.TryGet(userId, tenantId, out _).Should().BeFalse();
        second.TryGetSession(sessionId, userId, out _).Should().BeFalse();
    }

    private static UserAuthorizationSnapshot Snapshot(Role role)
    {
        return new UserAuthorizationSnapshot(
            UserIsActive: true,
            TokensValidAfter: null,
            MembershipIsActive: true,
            Role: role,
            TenantIsActive: true);
    }

    private sealed class MutableTimeProvider : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; }

        public override DateTimeOffset GetUtcNow() => UtcNow;
    }
}
