using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Identity.Application.Errors;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Application.Models;
using Delobytes.App.Backend.Identity.Application.Options;
using Delobytes.App.Backend.Identity.Application.Services;
using Delobytes.App.Backend.Identity.Domain.Entities;
using Delobytes.App.Backend.Identity.Infrastructure.Persistence;
using Delobytes.App.Backend.Identity.Infrastructure.Persistence.Repositories;
using Delobytes.App.Backend.Identity.Infrastructure.Services;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Moq;

namespace Delobytes.App.Backend.Tests.Infrastructure.Identity;

/// <summary>
/// Tests refresh-token sessions on the relational EF path: sliding expiry, the absolute cap,
/// rotation, reuse detection and revocation.
/// </summary>
public class SessionServiceTests : IDisposable
{
    private static readonly DateTimeOffset Start = new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);

    private readonly SqliteConnection _connection;
    private readonly IdentityDbContext _context;
    private readonly User _user;
    private readonly MutableTimeProvider _timeProvider = new(Start);
    private readonly SessionOptions _options = new()
    {
        SlidingLifetimeDays = 30,
        AbsoluteLifetimeDays = 180,
        SecureCookies = false,
        ConcurrentRefreshGraceSeconds = 10,
    };
    private readonly UserAuthorizationCache _authorizationCache;

    public SessionServiceTests()
    {
        _authorizationCache = new UserAuthorizationCache(
            _timeProvider,
            Microsoft.Extensions.Options.Options.Create(new IdentityOptions { AuthorizationCacheSeconds = 60 }));

        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        Mock<ITenantContext> tenantContext = new();
        tenantContext.Setup(t => t.TenantId).Returns((Guid?)null);

        DbContextOptions<IdentityDbContext> options = new DbContextOptionsBuilder<IdentityDbContext>()
            .UseSqlite(_connection)
            .Options;

        _context = new SqliteIdentityDbContext(options, tenantContext.Object);
        _context.Database.EnsureCreated();

        _user = new User
        {
            Id = Guid.NewGuid(),
            ExternalId = "user@example.com",
            IdentityProvider = "Local",
            Email = "user@example.com",
            NormalizedEmail = "user@example.com",
            CreatedAt = Start,
            IsActive = true,
        };

        _context.Users.Add(_user);
        _context.SaveChanges();
    }

    public void Dispose()
    {
        _context.Dispose();
        _connection.Dispose();
    }

    private SessionService BuildService(
        ISessionRepository? sessionRepository = null,
        IUserAuthorizationCache? authorizationCache = null)
    {
        Mock<ISessionMetadataProvider> metadata = new();
        metadata
            .Setup(provider => provider.GetCurrent())
            .Returns(new SessionMetadata("TestBrowser/1.0", "127.0.0.1"));

        return new SessionService(
            sessionRepository ?? new SessionRepository(_context),
            new UserRepository(_context),
            new TenantMembershipRepository(_context),
            authorizationCache ?? _authorizationCache,
            new UserTokenHasher(),
            metadata.Object,
            new IdentityTransactionFactory(_context),
            Microsoft.Extensions.Options.Options.Create(_options),
            _timeProvider);
    }

    private async Task<Tenant> AddActiveMembershipAsync(Guid userId)
    {
        Tenant tenant = new Tenant
        {
            Id = Guid.NewGuid(),
            Name = "Default tenant",
            CreatedAt = Start,
            IsActive = true,
        };

        _context.Tenants.Add(tenant);
        _context.TenantMemberships.Add(new TenantMembership
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            TenantId = tenant.Id,
            Role = Role.Administrator,
            CreatedAt = Start,
            IsActive = true,
        });
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        return tenant;
    }

    [Fact]
    public async Task CreateAsync_StoresSessionWithSlidingExpiryAndAbsoluteLimit()
    {
        // Act
        IssuedSession issued = await BuildService().CreateAsync(_user.Id, null, CancellationToken.None);

        // Assert
        UserSession session = await _context.UserSessions
            .Include(candidate => candidate.RefreshTokens)
            .SingleAsync(candidate => candidate.Id == issued.SessionId);

        session.CreatedAt.Should().Be(Start);
        session.LastUsedAt.Should().Be(Start);
        session.ExpiresAt.Should().Be(Start.AddDays(30));
        session.AbsoluteExpiresAt.Should().Be(Start.AddDays(180));
        session.UserAgent.Should().Be("TestBrowser/1.0");
        session.IpAddress.Should().Be("127.0.0.1");
        session.RefreshTokens.Should().ContainSingle();
        issued.RefreshToken.Should().NotBeNullOrWhiteSpace();
        issued.RefreshExpiresAt.Should().Be(Start.AddDays(30));
    }

    [Fact]
    public async Task RotateAsync_RepeatedActivity_SlidesExpiryButNeverPastAbsoluteLimit()
    {
        // Arrange
        SessionService service = BuildService();
        IssuedSession issued = await service.CreateAsync(_user.Id, null, CancellationToken.None);
        string token = issued.RefreshToken;

        // Act: keep refreshing every 20 days so the 30-day sliding window never expires.
        for (int refresh = 1; refresh <= 8; refresh++)
        {
            _timeProvider.Advance(TimeSpan.FromDays(20));
            SessionRotationResult rotation = await service.RotateAsync(token, CancellationToken.None);
            rotation.Status.Should().Be(SessionRotationStatus.Rotated);
            rotation.Session.Should().NotBeNull();
            token = rotation.Session!.RefreshToken;
        }

        _timeProvider.Advance(TimeSpan.FromDays(10));
        SessionRotationResult capped = await service.RotateAsync(token, CancellationToken.None);

        // Assert: at day 170 the sliding window would end at day 200, capped at day 180.
        capped.Status.Should().Be(SessionRotationStatus.Rotated);
        capped.Session!.RefreshExpiresAt.Should().Be(Start.AddDays(180));

        UserSession session = await _context.UserSessions.SingleAsync(candidate => candidate.Id == issued.SessionId);
        session.ExpiresAt.Should().Be(Start.AddDays(180));
        session.AbsoluteExpiresAt.Should().Be(Start.AddDays(180));
        session.LastUsedAt.Should().Be(Start.AddDays(170));
    }

    [Fact]
    public async Task RotateAsync_ReusedConsumedTokenAfterGrace_RevokesSessionAndRejectsCurrentToken()
    {
        // Arrange
        SessionService service = BuildService();
        IssuedSession issued = await service.CreateAsync(_user.Id, null, CancellationToken.None);

        _timeProvider.Advance(TimeSpan.FromMinutes(1));
        SessionRotationResult firstRotation = await service.RotateAsync(issued.RefreshToken, CancellationToken.None);
        firstRotation.Status.Should().Be(SessionRotationStatus.Rotated);
        RotatedSession first = firstRotation.Session!;

        // Act: presenting the consumed token again after the grace period signals theft/replay.
        _timeProvider.Advance(TimeSpan.FromMinutes(1));
        SessionRotationResult replay = await service.RotateAsync(issued.RefreshToken, CancellationToken.None);

        // Assert
        replay.Status.Should().Be(SessionRotationStatus.Invalid);

        UserSession session = await _context.UserSessions.SingleAsync(candidate => candidate.Id == issued.SessionId);
        session.RevokedAt.Should().Be(_timeProvider.GetUtcNow());
        session.RevokedReason.Should().Be("refresh_token_reuse");

        SessionRotationResult afterRevocation = await service.RotateAsync(first.RefreshToken, CancellationToken.None);
        afterRevocation.Status.Should().Be(SessionRotationStatus.Invalid);
    }

    [Fact]
    public async Task RotateAsync_ReplayedConsumedTokenWithinGrace_ReturnsConcurrentRefreshAndKeepsSessionActive()
    {
        // Arrange
        SessionService service = BuildService();
        IssuedSession issued = await service.CreateAsync(_user.Id, null, CancellationToken.None);

        _timeProvider.Advance(TimeSpan.FromMinutes(1));
        SessionRotationResult first = await service.RotateAsync(issued.RefreshToken, CancellationToken.None);
        first.Status.Should().Be(SessionRotationStatus.Rotated);

        // Act: a parallel request still presents the pre-rotation cookie.
        _timeProvider.Advance(TimeSpan.FromSeconds(1));
        SessionRotationResult replay = await service.RotateAsync(issued.RefreshToken, CancellationToken.None);

        // Assert: the session is not revoked and the rotated token remains usable.
        replay.Status.Should().Be(SessionRotationStatus.ConcurrentRefresh);

        UserSession session = await _context.UserSessions.SingleAsync(candidate => candidate.Id == issued.SessionId);
        session.RevokedAt.Should().BeNull();

        SessionRotationResult stillValid = await service.RotateAsync(first.Session!.RefreshToken, CancellationToken.None);
        stillValid.Status.Should().Be(SessionRotationStatus.Rotated);
    }

    [Fact]
    public async Task RotateAsync_AfterConsumedTokenDeletedByCleanup_ReturnsInvalidAndKeepsRotatedSessionActive()
    {
        // Arrange
        _options.SlidingLifetimeDays = 180;
        SessionService service = BuildService();
        IssuedSession issued = await service.CreateAsync(_user.Id, null, CancellationToken.None);

        _timeProvider.Advance(TimeSpan.FromMinutes(1));
        SessionRotationResult firstRotation = await service.RotateAsync(issued.RefreshToken, CancellationToken.None);
        firstRotation.Status.Should().Be(SessionRotationStatus.Rotated);
        string currentToken = firstRotation.Session!.RefreshToken;

        _timeProvider.Advance(TimeSpan.FromDays(31));
        DateTimeOffset cleanupThreshold = _timeProvider.GetUtcNow().AddDays(-1);
        SessionRepository repository = new SessionRepository(_context);
        int deletedTokens = await repository.DeleteRefreshTokensBeforeAsync(cleanupThreshold, CancellationToken.None);
        deletedTokens.Should().Be(1);
        _context.ChangeTracker.Clear();

        // Act: replay the consumed token that cleanup has already removed.
        SessionRotationResult replay = await service.RotateAsync(issued.RefreshToken, CancellationToken.None);

        // Assert: the old token is simply invalid and the active session remains usable.
        replay.Status.Should().Be(SessionRotationStatus.Invalid);

        UserSession session = await _context.UserSessions.SingleAsync(candidate => candidate.Id == issued.SessionId);
        session.RevokedAt.Should().BeNull();

        SessionRotationResult currentRotation = await service.RotateAsync(currentToken, CancellationToken.None);
        currentRotation.Status.Should().Be(SessionRotationStatus.Rotated);
    }

    [Fact]
    public async Task RotateAsync_SessionCreatedBeforeTokensValidAfter_RevokesSession()
    {
        // Arrange
        SessionService service = BuildService();
        IssuedSession issued = await service.CreateAsync(_user.Id, null, CancellationToken.None);

        _timeProvider.Advance(TimeSpan.FromMinutes(1));
        _user.TokensValidAfter = _timeProvider.GetUtcNow();
        await _context.SaveChangesAsync();

        // Act
        SessionRotationResult result = await service.RotateAsync(issued.RefreshToken, CancellationToken.None);

        // Assert
        result.Status.Should().Be(SessionRotationStatus.Invalid);

        UserSession session = await _context.UserSessions.SingleAsync(candidate => candidate.Id == issued.SessionId);
        session.RevokedAt.Should().Be(_timeProvider.GetUtcNow());
        session.RevokedReason.Should().Be("password_changed");
    }

    [Fact]
    public async Task RotateAsync_WhenSaveFails_RollsBackConsumedTokenAndNewToken()
    {
        // Arrange
        IssuedSession issued = await BuildService().CreateAsync(_user.Id, null, CancellationToken.None);
        _context.ChangeTracker.Clear();

        SessionService failingService = BuildService(
            new ThrowingOnSaveSessionRepository(new SessionRepository(_context)));

        // Act
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => failingService.RotateAsync(issued.RefreshToken, CancellationToken.None));

        // Assert: the transaction rolled back the consumption and the new token insert.
        _context.ChangeTracker.Clear();

        UserRefreshToken token = await _context.UserRefreshTokens
            .SingleAsync(candidate => candidate.SessionId == issued.SessionId);
        token.ConsumedAt.Should().BeNull();

        UserSession session = await _context.UserSessions.SingleAsync(candidate => candidate.Id == issued.SessionId);
        session.RevokedAt.Should().BeNull();

        (await _context.UserRefreshTokens.CountAsync(candidate => candidate.SessionId == issued.SessionId))
            .Should().Be(1);
    }

    [Fact]
    public async Task ChangeTenantAsync_ActiveSession_UpdatesTenant()
    {
        // Arrange
        SessionService service = BuildService();
        IssuedSession issued = await service.CreateAsync(_user.Id, null, CancellationToken.None);
        Guid tenantId = Guid.NewGuid();

        // Act
        bool changed = await service.ChangeTenantAsync(
            issued.SessionId,
            _user.Id,
            tenantId,
            CancellationToken.None);

        // Assert
        changed.Should().BeTrue();
        _context.ChangeTracker.Clear();
        UserSession session = await _context.UserSessions.SingleAsync(candidate => candidate.Id == issued.SessionId);
        session.TenantId.Should().Be(tenantId);
    }

    [Fact]
    public async Task ChangeTenantAsync_RevokedSession_ReturnsFalseAndKeepsTenant()
    {
        // Arrange
        SessionService service = BuildService();
        IssuedSession issued = await service.CreateAsync(_user.Id, null, CancellationToken.None);
        await service.RevokeAsync(_user.Id, issued.SessionId, CancellationToken.None);
        Guid tenantId = Guid.NewGuid();

        // Act
        bool changed = await service.ChangeTenantAsync(
            issued.SessionId,
            _user.Id,
            tenantId,
            CancellationToken.None);

        // Assert
        changed.Should().BeFalse();
        _context.ChangeTracker.Clear();
        UserSession session = await _context.UserSessions.SingleAsync(candidate => candidate.Id == issued.SessionId);
        session.TenantId.Should().BeNull();
    }

    [Fact]
    public async Task ChangeTenantAsync_ExpiredSession_ReturnsFalseAndKeepsTenant()
    {
        // Arrange
        SessionService service = BuildService();
        IssuedSession issued = await service.CreateAsync(_user.Id, null, CancellationToken.None);
        _timeProvider.Advance(TimeSpan.FromDays(31));
        Guid tenantId = Guid.NewGuid();

        // Act
        bool changed = await service.ChangeTenantAsync(
            issued.SessionId,
            _user.Id,
            tenantId,
            CancellationToken.None);

        // Assert
        changed.Should().BeFalse();
        _context.ChangeTracker.Clear();
        UserSession session = await _context.UserSessions.SingleAsync(candidate => candidate.Id == issued.SessionId);
        session.TenantId.Should().BeNull();
    }

    [Fact]
    public async Task GetActiveSnapshotAsync_AfterChangeTenant_ReturnsUpdatedTenant()
    {
        // Arrange
        SessionService service = BuildService();
        IssuedSession issued = await service.CreateAsync(_user.Id, null, CancellationToken.None);

        SessionValidationSnapshot? initial = await service.GetActiveSnapshotAsync(
            issued.SessionId,
            _user.Id,
            CancellationToken.None);
        initial.Should().NotBeNull();
        initial!.TenantId.Should().BeNull();

        Guid tenantId = Guid.NewGuid();

        // Act: the cached snapshot must be invalidated by the tenant change.
        bool changed = await service.ChangeTenantAsync(issued.SessionId, _user.Id, tenantId, CancellationToken.None);

        // Assert
        changed.Should().BeTrue();
        SessionValidationSnapshot? updated = await service.GetActiveSnapshotAsync(
            issued.SessionId,
            _user.Id,
            CancellationToken.None);
        updated.Should().NotBeNull();
        updated!.TenantId.Should().Be(tenantId);
    }

    [Fact]
    public async Task RotateAsync_SetupSessionAfterMembershipAppears_PromotesDefaultTenant()
    {
        // Arrange
        SessionService service = BuildService();
        IssuedSession issued = await service.CreateAsync(_user.Id, null, CancellationToken.None);
        Tenant tenant = await AddActiveMembershipAsync(_user.Id);

        // Act
        SessionRotationResult rotation = await service.RotateAsync(issued.RefreshToken, CancellationToken.None);

        // Assert
        rotation.Status.Should().Be(SessionRotationStatus.Rotated);
        rotation.Session.Should().NotBeNull();
        rotation.Session!.TenantId.Should().Be(tenant.Id);
        rotation.Session.Role.Should().Be(Role.Administrator);

        _context.ChangeTracker.Clear();
        UserSession persisted = await _context.UserSessions.SingleAsync(candidate => candidate.Id == issued.SessionId);
        persisted.TenantId.Should().Be(tenant.Id);
    }

    [Fact]
    public async Task RotateAsync_SetupSessionWithoutMemberships_KeepsTenantEmpty()
    {
        // Arrange
        SessionService service = BuildService();
        IssuedSession issued = await service.CreateAsync(_user.Id, null, CancellationToken.None);

        // Act
        SessionRotationResult rotation = await service.RotateAsync(issued.RefreshToken, CancellationToken.None);

        // Assert
        rotation.Status.Should().Be(SessionRotationStatus.Rotated);
        rotation.Session!.TenantId.Should().BeNull();
        rotation.Session.Role.Should().BeNull();
    }

    [Fact]
    public async Task RevokeAsync_OtherUsersSession_ReturnsFalseAndKeepsSessionActive()
    {
        // Arrange
        SessionService service = BuildService();
        IssuedSession issued = await service.CreateAsync(_user.Id, null, CancellationToken.None);

        // Act
        bool revoked = await service.RevokeAsync(Guid.NewGuid(), issued.SessionId, CancellationToken.None);

        // Assert
        revoked.Should().BeFalse();
        (await service.GetActiveAsync(_user.Id, CancellationToken.None))
            .Should().ContainSingle(session => session.SessionId == issued.SessionId);
    }

    [Fact]
    public async Task IsActiveAsync_CachesSessionUntilRevocation()
    {
        // Arrange
        SessionService service = BuildService();
        IssuedSession issued = await service.CreateAsync(_user.Id, null, CancellationToken.None);

        (await service.IsActiveAsync(issued.SessionId, _user.Id, CancellationToken.None)).Should().BeTrue();

        UserSession session = await _context.UserSessions.SingleAsync(s => s.Id == issued.SessionId);
        session.Revoke(Start, "direct_db_change");
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        // The cached active snapshot is used until the service invalidates it.
        (await service.IsActiveAsync(issued.SessionId, _user.Id, CancellationToken.None)).Should().BeTrue();

        // Revocation through the service invalidates the cache entry.
        await service.RevokeByRefreshTokenAsync(issued.RefreshToken, CancellationToken.None);
        (await service.IsActiveAsync(issued.SessionId, _user.Id, CancellationToken.None)).Should().BeFalse();
    }

    [Fact]
    public async Task IsActiveAsync_AfterRevokeAsync_InvalidatesCachedSession()
    {
        SessionService service = BuildService();
        IssuedSession issued = await service.CreateAsync(_user.Id, null, CancellationToken.None);
        (await service.IsActiveAsync(issued.SessionId, _user.Id, CancellationToken.None)).Should().BeTrue();

        bool revoked = await service.RevokeAsync(_user.Id, issued.SessionId, CancellationToken.None);

        revoked.Should().BeTrue();
        (await service.IsActiveAsync(issued.SessionId, _user.Id, CancellationToken.None)).Should().BeFalse();
    }

    [Fact]
    public async Task IsActiveAsync_AfterRevokeAllForUser_InvalidatesCachedSessions()
    {
        SessionService service = BuildService();
        IssuedSession first = await service.CreateAsync(_user.Id, null, CancellationToken.None);
        IssuedSession second = await service.CreateAsync(_user.Id, null, CancellationToken.None);

        (await service.IsActiveAsync(first.SessionId, _user.Id, CancellationToken.None)).Should().BeTrue();
        (await service.IsActiveAsync(second.SessionId, _user.Id, CancellationToken.None)).Should().BeTrue();

        await service.RevokeAllForUserAsync(_user.Id, "password_changed", CancellationToken.None);

        (await service.IsActiveAsync(first.SessionId, _user.Id, CancellationToken.None)).Should().BeFalse();
        (await service.IsActiveAsync(second.SessionId, _user.Id, CancellationToken.None)).Should().BeFalse();
    }

    [Fact]
    public async Task IsActiveAsync_EnforcesCachedExpiryBeforeCacheTtl()
    {
        // Arrange: make the session expire within the one-minute cache TTL.
        SessionService service = BuildService();
        IssuedSession issued = await service.CreateAsync(_user.Id, null, CancellationToken.None);

        UserSession session = await _context.UserSessions.SingleAsync(s => s.Id == issued.SessionId);
        session.ExpiresAt = Start.AddSeconds(30);
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        (await service.IsActiveAsync(issued.SessionId, _user.Id, CancellationToken.None)).Should().BeTrue();

        // Act: still inside the cache TTL, but past the cached sliding expiry.
        _timeProvider.Advance(TimeSpan.FromSeconds(31));

        // Assert
        (await service.IsActiveAsync(issued.SessionId, _user.Id, CancellationToken.None)).Should().BeFalse();
    }

    [Fact]
    public async Task CreateAsync_AtActiveSessionLimit_RevokesOldestAndKeepsNewest()
    {
        // Arrange
        _options.MaxActiveSessionsPerUser = 2;
        SessionService service = BuildService();
        IssuedSession first = await service.CreateAsync(_user.Id, null, CancellationToken.None);
        _timeProvider.Advance(TimeSpan.FromMinutes(1));
        IssuedSession second = await service.CreateAsync(_user.Id, null, CancellationToken.None);
        (await service.IsActiveAsync(first.SessionId, _user.Id, CancellationToken.None)).Should().BeTrue();
        _timeProvider.Advance(TimeSpan.FromMinutes(1));

        // Act
        IssuedSession third = await service.CreateAsync(_user.Id, null, CancellationToken.None);

        // Assert
        _context.ChangeTracker.Clear();
        UserSession revoked = await _context.UserSessions.SingleAsync(session => session.Id == first.SessionId);
        revoked.RevokedReason.Should().Be("session_limit");
        revoked.RevokedAt.Should().Be(_timeProvider.GetUtcNow());

        IReadOnlyList<SessionInfo> active = await service.GetActiveAsync(_user.Id, CancellationToken.None);
        active.Should().HaveCount(2);
        active.Select(session => session.SessionId).Should().BeEquivalentTo(new[] { second.SessionId, third.SessionId });
        (await service.IsActiveAsync(first.SessionId, _user.Id, CancellationToken.None)).Should().BeFalse();
    }

    [Fact]
    public async Task CreateAsync_AboveNewSessionLimit_ThrowsRateLimitedWithoutCreatingSession()
    {
        // Arrange
        _options.MaxNewSessionsPerUser = 2;
        _options.NewSessionWindowMinutes = 15;
        SessionService service = BuildService();
        await service.CreateAsync(_user.Id, null, CancellationToken.None);
        _timeProvider.Advance(TimeSpan.FromMinutes(1));
        await service.CreateAsync(_user.Id, null, CancellationToken.None);
        _timeProvider.Advance(TimeSpan.FromMinutes(1));

        // Act
        Func<Task> act = () => service.CreateAsync(_user.Id, null, CancellationToken.None);

        // Assert
        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(IdentityErrorCodes.SessionRateLimited);
        (await _context.UserSessions.CountAsync()).Should().Be(2);
    }

    [Fact]
    public async Task CreateAsync_AfterNewSessionWindow_AllowsAnotherSession()
    {
        // Arrange
        _options.MaxNewSessionsPerUser = 1;
        _options.NewSessionWindowMinutes = 15;
        SessionService service = BuildService();
        await service.CreateAsync(_user.Id, null, CancellationToken.None);
        _timeProvider.Advance(TimeSpan.FromMinutes(16));

        // Act
        IssuedSession issued = await service.CreateAsync(_user.Id, null, CancellationToken.None);

        // Assert
        (await _context.UserSessions.CountAsync()).Should().Be(2);
        issued.SessionId.Should().NotBeEmpty();
    }

    [Fact]
    public async Task CreateAsync_AfterLogoutWithinWindow_AllowsNewSession()
    {
        // Arrange
        _options.MaxNewSessionsPerUser = 2;
        _options.NewSessionWindowMinutes = 15;
        SessionService service = BuildService();
        IssuedSession first = await service.CreateAsync(_user.Id, null, CancellationToken.None);
        _timeProvider.Advance(TimeSpan.FromMinutes(1));
        await service.CreateAsync(_user.Id, null, CancellationToken.None);

        // Act: the logged-out session must no longer count against the creation window.
        await service.RevokeByRefreshTokenAsync(first.RefreshToken, CancellationToken.None);
        IssuedSession replacement = await service.CreateAsync(_user.Id, null, CancellationToken.None);

        // Assert
        replacement.SessionId.Should().NotBeEmpty();
        (await service.GetActiveAsync(_user.Id, CancellationToken.None)).Should().HaveCount(2);
    }

    [Fact]
    public async Task CreateAsync_ExpiredSessionWithinWindow_DoesNotCountTowardLimit()
    {
        // Arrange
        _options.MaxNewSessionsPerUser = 1;
        SessionService service = BuildService();
        IssuedSession expired = await service.CreateAsync(_user.Id, null, CancellationToken.None);

        UserSession session = await _context.UserSessions.SingleAsync(candidate => candidate.Id == expired.SessionId);
        session.ExpiresAt = Start.AddSeconds(-1);
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        // Act
        IssuedSession replacement = await service.CreateAsync(_user.Id, null, CancellationToken.None);

        // Assert
        replacement.SessionId.Should().NotBeEmpty();
        (await service.GetActiveAsync(_user.Id, CancellationToken.None)).Should().ContainSingle();
    }

    [Fact]
    public async Task GetPageAsync_ReturnsRequestedPageOrderedByLastUse()
    {
        // Arrange
        SessionService service = BuildService();
        List<Guid> ids = new List<Guid>();

        for (int index = 0; index < 5; index++)
        {
            IssuedSession issued = await service.CreateAsync(_user.Id, null, CancellationToken.None);
            ids.Add(issued.SessionId);
            _timeProvider.Advance(TimeSpan.FromMinutes(1));
        }

        // Act
        SessionPage firstPage = await service.GetPageAsync(_user.Id, 1, 2, CancellationToken.None);
        SessionPage secondPage = await service.GetPageAsync(_user.Id, 2, 2, CancellationToken.None);
        SessionPage thirdPage = await service.GetPageAsync(_user.Id, 3, 2, CancellationToken.None);

        // Assert
        firstPage.TotalCount.Should().Be(5);
        firstPage.Items.Select(session => session.SessionId).Should().Equal(ids[4], ids[3]);
        firstPage.HasMore.Should().BeTrue();
        secondPage.Items.Select(session => session.SessionId).Should().Equal(ids[2], ids[1]);
        secondPage.HasMore.Should().BeTrue();
        thirdPage.Items.Select(session => session.SessionId).Should().Equal(ids[0]);
        thirdPage.HasMore.Should().BeFalse();
    }

    [Fact]
    public async Task GetPageAsync_ClampsPageSizeAndHandlesPageBeyondEnd()
    {
        SessionService service = BuildService();
        await service.CreateAsync(_user.Id, null, CancellationToken.None);

        SessionPage clamped = await service.GetPageAsync(_user.Id, 1, 1000, CancellationToken.None);
        SessionPage beyond = await service.GetPageAsync(_user.Id, 1000000, 20, CancellationToken.None);

        clamped.PageSize.Should().Be(100);
        clamped.Items.Should().ContainSingle();
        beyond.Items.Should().BeEmpty();
        beyond.TotalCount.Should().Be(1);
        beyond.HasMore.Should().BeFalse();
    }

    [Fact]
    public async Task RevokeAllForUserAsync_RevokesActiveSessionsAndRemovesThemFromList()
    {
        // Arrange
        SessionService service = BuildService();
        IssuedSession first = await service.CreateAsync(_user.Id, null, CancellationToken.None);
        IssuedSession second = await service.CreateAsync(_user.Id, null, CancellationToken.None);

        // Act
        int revoked = await service.RevokeAllForUserAsync(_user.Id, "password_changed", CancellationToken.None);

        // Assert
        revoked.Should().Be(2);
        (await service.GetActiveAsync(_user.Id, CancellationToken.None)).Should().BeEmpty();

        // RevokeAll uses a set-based UPDATE, so the tracker from the setup calls still holds the
        // old state; the next HTTP request would start with a fresh scope just like this clear.
        _context.ChangeTracker.Clear();

        (await service.RotateAsync(first.RefreshToken, CancellationToken.None))
            .Status.Should().Be(SessionRotationStatus.Invalid);
        (await service.RotateAsync(second.RefreshToken, CancellationToken.None))
            .Status.Should().Be(SessionRotationStatus.Invalid);

        List<UserSession> sessions = await _context.UserSessions.ToListAsync();
        sessions.Should().OnlyContain(session => session.RevokedReason == "password_changed");
    }

    private sealed class ThrowingOnSaveSessionRepository : ISessionRepository
    {
        private readonly ISessionRepository _inner;

        public ThrowingOnSaveSessionRepository(ISessionRepository inner)
        {
            _inner = inner;
        }

        public Task LockUserSessionCreationAsync(Guid userId, CancellationToken cancellationToken)
        {
            return _inner.LockUserSessionCreationAsync(userId, cancellationToken);
        }

        public Task<UserSession?> FindByIdAsync(Guid sessionId, CancellationToken cancellationToken)
        {
            return _inner.FindByIdAsync(sessionId, cancellationToken);
        }

        public Task<UserSession?> FindForValidationAsync(Guid sessionId, CancellationToken cancellationToken)
        {
            return _inner.FindForValidationAsync(sessionId, cancellationToken);
        }

        public Task<UserRefreshToken?> FindRefreshTokenByHashAsync(
            string tokenHash,
            CancellationToken cancellationToken)
        {
            return _inner.FindRefreshTokenByHashAsync(tokenHash, cancellationToken);
        }

        public Task<bool> IsActiveAsync(
            Guid sessionId,
            Guid userId,
            DateTimeOffset now,
            CancellationToken cancellationToken)
        {
            return _inner.IsActiveAsync(sessionId, userId, now, cancellationToken);
        }

        public Task<DateTimeOffset?> GetRefreshTokenConsumedAtAsync(
            Guid tokenId,
            CancellationToken cancellationToken)
        {
            return _inner.GetRefreshTokenConsumedAtAsync(tokenId, cancellationToken);
        }

        public Task<bool> TryConsumeRefreshTokenAsync(
            Guid tokenId,
            DateTimeOffset now,
            CancellationToken cancellationToken)
        {
            return _inner.TryConsumeRefreshTokenAsync(tokenId, now, cancellationToken);
        }

        public void AddSession(UserSession session)
        {
            _inner.AddSession(session);
        }

        public void AddRefreshToken(UserRefreshToken token)
        {
            _inner.AddRefreshToken(token);
        }

        public Task<IReadOnlyList<UserSession>> GetActiveByUserAsync(
            Guid userId,
            DateTimeOffset now,
            CancellationToken cancellationToken)
        {
            return _inner.GetActiveByUserAsync(userId, now, cancellationToken);
        }

        public Task<IReadOnlyList<UserSession>> GetActivePageByUserAsync(
            Guid userId,
            DateTimeOffset now,
            int skip,
            int take,
            CancellationToken cancellationToken)
        {
            return _inner.GetActivePageByUserAsync(userId, now, skip, take, cancellationToken);
        }

        public Task<int> CountActiveByUserAsync(
            Guid userId,
            DateTimeOffset now,
            CancellationToken cancellationToken)
        {
            return _inner.CountActiveByUserAsync(userId, now, cancellationToken);
        }

        public Task<IReadOnlyList<UserSession>> GetOldestActiveByUserAsync(
            Guid userId,
            DateTimeOffset now,
            int count,
            CancellationToken cancellationToken)
        {
            return _inner.GetOldestActiveByUserAsync(userId, now, count, cancellationToken);
        }

        public Task<int> CountActiveCreatedSinceAsync(
            Guid userId,
            DateTimeOffset since,
            DateTimeOffset now,
            CancellationToken cancellationToken)
        {
            return _inner.CountActiveCreatedSinceAsync(userId, since, now, cancellationToken);
        }

        public Task<int> RevokeAllForUserAsync(
            Guid userId,
            DateTimeOffset now,
            string reason,
            CancellationToken cancellationToken)
        {
            return _inner.RevokeAllForUserAsync(userId, now, reason, cancellationToken);
        }

        public Task<int> RevokeAllForUserTenantAsync(
            Guid userId,
            Guid tenantId,
            DateTimeOffset now,
            string reason,
            CancellationToken cancellationToken)
        {
            return _inner.RevokeAllForUserTenantAsync(userId, tenantId, now, reason, cancellationToken);
        }

        public Task<int> DeleteExpiredBeforeAsync(DateTimeOffset threshold, CancellationToken cancellationToken)
        {
            return _inner.DeleteExpiredBeforeAsync(threshold, cancellationToken);
        }

        public Task<int> DeleteRefreshTokensBeforeAsync(DateTimeOffset threshold, CancellationToken cancellationToken)
        {
            return _inner.DeleteRefreshTokensBeforeAsync(threshold, cancellationToken);
        }

        public Task<int> SaveChangesAsync(CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("Simulated save failure.");
        }
    }

    private sealed class MutableTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow;

        public MutableTimeProvider(DateTimeOffset utcNow)
        {
            _utcNow = utcNow;
        }

        public override DateTimeOffset GetUtcNow()
        {
            return _utcNow;
        }

        public void Advance(TimeSpan duration)
        {
            _utcNow = _utcNow.Add(duration);
        }
    }
}
