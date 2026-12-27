using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Identity.Domain.Entities;
using Delobytes.App.Backend.Identity.Infrastructure.Persistence;
using Delobytes.App.Backend.Identity.Infrastructure.Persistence.Repositories;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace Delobytes.App.Backend.Tests.Infrastructure.Identity;

/// <summary>
/// Tests cleanup predicates on the relational EF path: expired and revoked sessions, and stale
/// refresh tokens are deleted while active and recently expired or consumed rows are kept.
/// </summary>
public class SessionCleanupRepositoryTests : IDisposable
{
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);

    private readonly SqliteConnection _connection;
    private readonly IdentityDbContext _context;
    private readonly User _user;

    public SessionCleanupRepositoryTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        Mock<ITenantContext> tenantContext = new();
        tenantContext.Setup(context => context.TenantId).Returns((Guid?)null);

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
            CreatedAt = Now.AddDays(-100),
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

    [Fact]
    public async Task DeleteExpiredBeforeAsync_DeletesExpiredAndOldRevokedSessionsAndKeepsFreshOnes()
    {
        // Arrange
        Guid expiredId = Guid.NewGuid();
        Guid oldRevokedId = Guid.NewGuid();
        Guid activeId = Guid.NewGuid();
        Guid freshRevokedId = Guid.NewGuid();
        Guid freshExpiredId = Guid.NewGuid();

        _context.UserSessions.AddRange(
            BuildSession(expiredId, Now.AddDays(-31), Now.AddDays(-31)),
            BuildSession(oldRevokedId, Now.AddDays(10), Now.AddDays(20), revokedAt: Now.AddDays(-31)),
            BuildSession(activeId, Now.AddDays(10), Now.AddDays(20)),
            BuildSession(freshRevokedId, Now.AddDays(10), Now.AddDays(20), revokedAt: Now.AddDays(-1)),
            BuildSession(freshExpiredId, Now.AddDays(-1), Now.AddDays(20)));
        await _context.SaveChangesAsync();

        SessionRepository repository = new SessionRepository(_context);
        DateTimeOffset threshold = Now.AddDays(-30);

        // Act
        int deleted = await repository.DeleteExpiredBeforeAsync(threshold, CancellationToken.None);

        // Assert
        deleted.Should().Be(2);
        _context.ChangeTracker.Clear();

        List<Guid> remaining = await _context.UserSessions.Select(session => session.Id).ToListAsync();
        remaining.Should().BeEquivalentTo(new[] { activeId, freshRevokedId, freshExpiredId });
    }

    [Fact]
    public async Task DeleteRefreshTokensBeforeAsync_DeletesExpiredAndOldConsumedTokensAndKeepsFreshOnes()
    {
        // Arrange
        Guid sessionId = Guid.NewGuid();
        _context.UserSessions.Add(BuildSession(sessionId, Now.AddDays(30), Now.AddDays(60)));

        Guid activeId = Guid.NewGuid();
        Guid expiredId = Guid.NewGuid();
        Guid oldConsumedId = Guid.NewGuid();
        Guid freshConsumedId = Guid.NewGuid();
        Guid freshExpiredId = Guid.NewGuid();

        _context.UserRefreshTokens.AddRange(
            BuildToken(activeId, sessionId, Now.AddDays(30)),
            BuildToken(expiredId, sessionId, Now.AddDays(-31)),
            BuildToken(oldConsumedId, sessionId, Now.AddDays(30), consumedAt: Now.AddDays(-31)),
            BuildToken(freshConsumedId, sessionId, Now.AddDays(30), consumedAt: Now.AddDays(-1)),
            BuildToken(freshExpiredId, sessionId, Now.AddDays(-1)));
        await _context.SaveChangesAsync();

        SessionRepository repository = new SessionRepository(_context);
        DateTimeOffset threshold = Now.AddDays(-30);

        // Act
        int deleted = await repository.DeleteRefreshTokensBeforeAsync(threshold, CancellationToken.None);

        // Assert
        deleted.Should().Be(2);
        _context.ChangeTracker.Clear();

        List<Guid> remaining = await _context.UserRefreshTokens.Select(token => token.Id).ToListAsync();
        remaining.Should().BeEquivalentTo(new[] { activeId, freshConsumedId, freshExpiredId });
    }

    private UserSession BuildSession(
        Guid sessionId,
        DateTimeOffset expiresAt,
        DateTimeOffset absoluteExpiresAt,
        DateTimeOffset? revokedAt = null)
    {
        return new UserSession
        {
            Id = sessionId,
            UserId = _user.Id,
            CreatedAt = Now.AddDays(-60),
            LastUsedAt = Now.AddDays(-60),
            ExpiresAt = expiresAt,
            AbsoluteExpiresAt = absoluteExpiresAt,
            RevokedAt = revokedAt,
            RevokedReason = revokedAt.HasValue ? "logout" : null,
            UserAgent = "TestBrowser/1.0",
            IpAddress = "127.0.0.1",
        };
    }

    private static UserRefreshToken BuildToken(
        Guid tokenId,
        Guid sessionId,
        DateTimeOffset expiresAt,
        DateTimeOffset? consumedAt = null)
    {
        return new UserRefreshToken
        {
            Id = tokenId,
            SessionId = sessionId,
            TokenHash = tokenId.ToString("N"),
            CreatedAt = Now.AddDays(-60),
            ExpiresAt = expiresAt,
            ConsumedAt = consumedAt,
        };
    }
}
