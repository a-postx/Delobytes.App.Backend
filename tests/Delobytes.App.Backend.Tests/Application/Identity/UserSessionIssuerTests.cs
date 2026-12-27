using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Identity.Application.Errors;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Application.Models;
using Delobytes.App.Backend.Identity.Application.Services;
using Delobytes.App.Backend.Identity.Domain.Entities;
using FluentAssertions;
using Moq;

namespace Delobytes.App.Backend.Tests.Application.Identity;

/// <summary>
/// Tests for the shared session issuer used by login, registration and OAuth callbacks.
/// </summary>
public class UserSessionIssuerTests
{
    private readonly Mock<IUserRepository> _userRepository = new();
    private readonly Mock<ITenantMembershipRepository> _membershipRepository = new();
    private readonly Mock<IJwtTokenService> _jwtTokenService = new();
    private readonly Mock<ISessionService> _sessionService = new();

    private UserSessionIssuer BuildIssuer()
        => new UserSessionIssuer(
            _userRepository.Object,
            _membershipRepository.Object,
            _jwtTokenService.Object,
            _sessionService.Object,
            TimeProvider.System);

    private static User BuildUser(Guid? lastActiveTenantId = null)
        => new User
        {
            Id = Guid.NewGuid(),
            ExternalId = "user@example.com",
            IdentityProvider = "Local",
            Email = "user@example.com",
            NormalizedEmail = "user@example.com",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
            LastActiveTenantId = lastActiveTenantId,
        };

    private static TenantMembership BuildMembership(Guid userId, Guid tenantId, Role role = Role.Manager)
        => new TenantMembership
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            TenantId = tenantId,
            Role = role,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };

    private static IssuedSession BuildIssuedSession(DateTimeOffset? expiresAt = null)
        => new IssuedSession(Guid.NewGuid(), "refresh-token", expiresAt ?? DateTimeOffset.UtcNow.AddDays(30));

    [Fact]
    public async Task IssueAsync_UserWithoutMemberships_ReturnsSetupTokenAndCreatesSession()
    {
        // Arrange
        User user = BuildUser();
        IssuedSession session = BuildIssuedSession();

        _membershipRepository
            .Setup(r => r.GetActiveByUserAsync(user.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<TenantMembership>());
        _sessionService
            .Setup(s => s.CreateAsync(user.Id, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(session);
        _jwtTokenService
            .Setup(j => j.GenerateToken(user.Id, null, null, session.SessionId))
            .Returns("setup-token");

        // Act
        Delobytes.App.Backend.Identity.Application.Commands.LoginResponse response =
            await BuildIssuer().IssueAsync(user, CancellationToken.None);

        // Assert
        response.RequiresTenantSetup.Should().BeTrue();
        response.AccessToken.Should().Be("setup-token");
        response.UserId.Should().Be(user.Id);
        response.TenantId.Should().BeNull();
        response.RefreshToken.Should().Be(session.RefreshToken);
        response.RefreshTokenExpiresAt.Should().Be(session.RefreshExpiresAt);
        response.SessionId.Should().Be(session.SessionId);
        user.LastLoginAt.Should().NotBeNull();
        user.LastActiveTenantId.Should().BeNull();

        _sessionService.Verify(s => s.CreateAsync(user.Id, null, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task IssueAsync_UserWithLastActiveTenant_SelectsThatTenant()
    {
        // Arrange
        Guid tenant1Id = Guid.NewGuid();
        Guid tenant2Id = Guid.NewGuid();
        User user = BuildUser(lastActiveTenantId: tenant2Id);
        IssuedSession session = BuildIssuedSession();

        _membershipRepository
            .Setup(r => r.GetActiveByUserAsync(user.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                BuildMembership(user.Id, tenant1Id, Role.Administrator),
                BuildMembership(user.Id, tenant2Id, Role.Manager),
            });
        _sessionService
            .Setup(s => s.CreateAsync(user.Id, tenant2Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(session);
        _jwtTokenService
            .Setup(j => j.GenerateToken(user.Id, tenant2Id, Role.Manager, session.SessionId))
            .Returns("jwt");

        // Act
        Delobytes.App.Backend.Identity.Application.Commands.LoginResponse response =
            await BuildIssuer().IssueAsync(user, CancellationToken.None);

        // Assert
        response.TenantId.Should().Be(tenant2Id);
        response.AccessToken.Should().Be("jwt");
        response.RequiresTenantSetup.Should().BeFalse();

        _jwtTokenService.Verify(j => j.GenerateToken(user.Id, tenant2Id, Role.Manager, session.SessionId), Times.Once);
    }

    [Fact]
    public async Task IssueAsync_LastActiveTenantNoLongerActive_FallsBackToFirstMembership()
    {
        // Arrange
        Guid tenant1Id = Guid.NewGuid();
        User user = BuildUser(lastActiveTenantId: Guid.NewGuid());
        IssuedSession session = BuildIssuedSession();

        _membershipRepository
            .Setup(r => r.GetActiveByUserAsync(user.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { BuildMembership(user.Id, tenant1Id, Role.ReadOnly) });
        _sessionService
            .Setup(s => s.CreateAsync(user.Id, tenant1Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(session);
        _jwtTokenService
            .Setup(j => j.GenerateToken(user.Id, tenant1Id, Role.ReadOnly, session.SessionId))
            .Returns("jwt");

        // Act
        await BuildIssuer().IssueAsync(user, CancellationToken.None);

        // Assert
        user.LastActiveTenantId.Should().Be(tenant1Id);
        _jwtTokenService.Verify(j => j.GenerateToken(user.Id, tenant1Id, Role.ReadOnly, session.SessionId), Times.Once);
    }

    [Fact]
    public async Task IssueAsync_UserWithoutLastActiveTenant_SelectsFirstMembershipAndRemembersIt()
    {
        // Arrange
        Guid tenant1Id = Guid.NewGuid();
        Guid tenant2Id = Guid.NewGuid();
        User user = BuildUser();
        IssuedSession session = BuildIssuedSession();

        _membershipRepository
            .Setup(r => r.GetActiveByUserAsync(user.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                BuildMembership(user.Id, tenant1Id),
                BuildMembership(user.Id, tenant2Id),
            });
        _sessionService
            .Setup(s => s.CreateAsync(user.Id, tenant1Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(session);
        _jwtTokenService
            .Setup(j => j.GenerateToken(user.Id, tenant1Id, Role.Manager, session.SessionId))
            .Returns("jwt");

        // Act
        await BuildIssuer().IssueAsync(user, CancellationToken.None);

        // Assert
        user.LastActiveTenantId.Should().Be(tenant1Id);
        _sessionService.Verify(s => s.CreateAsync(user.Id, tenant1Id, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RefreshAsync_RotatedSession_ReturnsNewAccessAndRefreshTokens()
    {
        // Arrange
        Guid userId = Guid.NewGuid();
        Guid tenantId = Guid.NewGuid();
        Guid sessionId = Guid.NewGuid();
        RotatedSession rotated = new RotatedSession(
            sessionId,
            userId,
            tenantId,
            Role.Manager,
            "new-refresh-token",
            DateTimeOffset.UtcNow.AddDays(30));

        _sessionService
            .Setup(s => s.RotateAsync("old-refresh-token", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SessionRotationResult(SessionRotationStatus.Rotated, rotated));
        _jwtTokenService
            .Setup(j => j.GenerateToken(userId, tenantId, Role.Manager, sessionId))
            .Returns("new-jwt");

        // Act
        Delobytes.App.Backend.Identity.Application.Commands.LoginResponse response =
            await BuildIssuer().RefreshAsync("old-refresh-token", CancellationToken.None);

        // Assert
        response.AccessToken.Should().Be("new-jwt");
        response.RefreshToken.Should().Be("new-refresh-token");
        response.RefreshTokenExpiresAt.Should().Be(rotated.RefreshExpiresAt);
        response.SessionId.Should().Be(sessionId);
        response.TenantId.Should().Be(tenantId);
        response.RequiresTenantSetup.Should().BeFalse();
    }

    [Fact]
    public async Task RefreshAsync_ConcurrentRefresh_ThrowsConflictWithoutIssuingToken()
    {
        // Arrange
        _sessionService
            .Setup(s => s.RotateAsync("old-refresh-token", It.IsAny<CancellationToken>()))
            .ReturnsAsync(SessionRotationResult.ConcurrentRefresh);

        // Act
        AppException exception = await Assert.ThrowsAsync<AppException>(
            () => BuildIssuer().RefreshAsync("old-refresh-token", CancellationToken.None));

        // Assert
        exception.Code.Should().Be(IdentityErrorCodes.SessionRefreshConflict);
        _jwtTokenService.Verify(
            j => j.GenerateToken(It.IsAny<Guid>(), It.IsAny<Guid?>(), It.IsAny<Role?>(), It.IsAny<Guid?>()),
            Times.Never);
    }
}
