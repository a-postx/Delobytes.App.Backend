using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Identity.Application.Commands;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Domain.Entities;
using Moq;

namespace Delobytes.App.Backend.Tests.Application.Identity.Commands;

public class SwitchTenantCommandHandlerTests
{
    private readonly Mock<ITenantMembershipRepository> _membershipRepositoryMock;
    private readonly Mock<IUserRepository> _userRepositoryMock;
    private readonly Mock<ISessionService> _sessionServiceMock;
    private readonly Mock<IJwtTokenService> _jwtTokenServiceMock;
    private readonly Mock<IIdentityTransactionFactory> _transactionFactoryMock;
    private readonly Mock<IIdentityTransaction> _transactionMock;
    private readonly SwitchTenantCommandHandler _handler;

    public SwitchTenantCommandHandlerTests()
    {
        _membershipRepositoryMock = new Mock<ITenantMembershipRepository>();
        _userRepositoryMock = new Mock<IUserRepository>();
        _sessionServiceMock = new Mock<ISessionService>();
        _jwtTokenServiceMock = new Mock<IJwtTokenService>();
        _transactionFactoryMock = new Mock<IIdentityTransactionFactory>();
        _transactionMock = new Mock<IIdentityTransaction>();

        _transactionFactoryMock
            .Setup(factory => factory.BeginAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(_transactionMock.Object);

        _handler = new SwitchTenantCommandHandler(
            _membershipRepositoryMock.Object,
            _userRepositoryMock.Object,
            _sessionServiceMock.Object,
            _jwtTokenServiceMock.Object,
            _transactionFactoryMock.Object);
    }

    [Fact]
    public async Task Handle_WhenSwitchingTenant_ShouldUpdateLastActiveTenantId()
    {
        // Arrange
        Guid userId = Guid.NewGuid();
        Guid sourceTenantId = Guid.NewGuid();
        Guid targetTenantId = Guid.NewGuid();

        User user = new User
        {
            Id = userId,
            Email = "test@example.com",
            ExternalId = "test@example.com",
            IdentityProvider = "Local",
            IsActive = true,
            LastActiveTenantId = sourceTenantId,
            CreatedAt = DateTimeOffset.UtcNow
        };

        TenantMembership targetMembership = new TenantMembership
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            TenantId = targetTenantId,
            Role = Role.Administrator,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow
        };

        SwitchTenantCommand command = new SwitchTenantCommand
        {
            UserId = userId,
            TargetTenantId = targetTenantId
        };

        _membershipRepositoryMock
            .Setup(x => x.FindActiveByUserAndTenantAsync(userId, targetTenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(targetMembership);

        _userRepositoryMock
            .Setup(x => x.FindByIdAsync(userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);

        _userRepositoryMock
            .Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        _jwtTokenServiceMock
            .Setup(x => x.GenerateToken(userId, targetTenantId, Role.Administrator))
            .Returns("new_jwt_token");

        // Act
        SwitchTenantResponse response = await _handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.NotNull(response);
        Assert.Equal("new_jwt_token", response.AccessToken);
        Assert.Equal(targetTenantId, user.LastActiveTenantId);

        _userRepositoryMock.Verify(
            x => x.FindByIdAsync(userId, It.IsAny<CancellationToken>()),
            Times.Once);

        _userRepositoryMock.Verify(
            x => x.SaveChangesAsync(It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_WhenMembershipNotFound_ShouldThrowInvalidOperationException()
    {
        // Arrange
        Guid userId = Guid.NewGuid();
        Guid targetTenantId = Guid.NewGuid();

        SwitchTenantCommand command = new SwitchTenantCommand
        {
            UserId = userId,
            TargetTenantId = targetTenantId
        };

        _membershipRepositoryMock
            .Setup(x => x.FindActiveByUserAndTenantAsync(userId, targetTenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((TenantMembership?)null);

        // Act & Assert
        AppException exception = await Assert.ThrowsAsync<AppException>(
            () => _handler.Handle(command, CancellationToken.None));

        Assert.Equal(IdentityErrorCodes.MembershipNotFound, exception.Code);

        _userRepositoryMock.Verify(
            x => x.FindByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);

        _userRepositoryMock.Verify(
            x => x.SaveChangesAsync(It.IsAny<CancellationToken>()),
            Times.Never);
    }

    // странный тест, но пусть будет
    [Fact]
    public async Task Handle_WhenUserNotFound_ShouldStillGenerateToken()
    {
        // Arrange
        Guid userId = Guid.NewGuid();
        Guid targetTenantId = Guid.NewGuid();

        TenantMembership targetMembership = new TenantMembership
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            TenantId = targetTenantId,
            Role = Role.Administrator,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow
        };

        SwitchTenantCommand command = new SwitchTenantCommand
        {
            UserId = userId,
            TargetTenantId = targetTenantId
        };

        _membershipRepositoryMock
            .Setup(x => x.FindActiveByUserAndTenantAsync(userId, targetTenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(targetMembership);

        _userRepositoryMock
            .Setup(x => x.FindByIdAsync(userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((User?)null);

        _jwtTokenServiceMock
            .Setup(x => x.GenerateToken(userId, targetTenantId, Role.Administrator))
            .Returns("jwt_token");

        // Act
        SwitchTenantResponse response = await _handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.NotNull(response);
        Assert.Equal("jwt_token", response.AccessToken);

        _userRepositoryMock.Verify(
            x => x.SaveChangesAsync(It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_ShouldGenerateTokenWithCorrectRole()
    {
        // Arrange
        Guid userId = Guid.NewGuid();
        Guid targetTenantId = Guid.NewGuid();

        User user = new User
        {
            Id = userId,
            Email = "test@example.com",
            ExternalId = "test@example.com",
            IdentityProvider = "Local",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow
        };

        TenantMembership targetMembership = new TenantMembership
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            TenantId = targetTenantId,
            Role = Role.Administrator,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow
        };

        SwitchTenantCommand command = new SwitchTenantCommand
        {
            UserId = userId,
            TargetTenantId = targetTenantId
        };

        _membershipRepositoryMock
            .Setup(x => x.FindActiveByUserAndTenantAsync(userId, targetTenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(targetMembership);

        _userRepositoryMock
            .Setup(x => x.FindByIdAsync(userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);

        _userRepositoryMock
            .Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        _jwtTokenServiceMock
            .Setup(x => x.GenerateToken(userId, targetTenantId, Role.Administrator))
            .Returns("admin_jwt_token");

        // Act
        SwitchTenantResponse response = await _handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.Equal("admin_jwt_token", response.AccessToken);

        _jwtTokenServiceMock.Verify(
            x => x.GenerateToken(userId, targetTenantId, Role.Administrator),
            Times.Once);
    }

    [Fact]
    public async Task Handle_WithSessionId_ChangesSessionTenantInsideTransaction()
    {
        // Arrange
        Guid userId = Guid.NewGuid();
        Guid targetTenantId = Guid.NewGuid();
        Guid sessionId = Guid.NewGuid();

        User user = new User
        {
            Id = userId,
            Email = "test@example.com",
            ExternalId = "test@example.com",
            IdentityProvider = "Local",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        TenantMembership targetMembership = new TenantMembership
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            TenantId = targetTenantId,
            Role = Role.Administrator,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        SwitchTenantCommand command = new SwitchTenantCommand
        {
            UserId = userId,
            TargetTenantId = targetTenantId,
            SessionId = sessionId,
        };

        _membershipRepositoryMock
            .Setup(x => x.FindActiveByUserAndTenantAsync(userId, targetTenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(targetMembership);
        _userRepositoryMock
            .Setup(x => x.FindByIdAsync(userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        _userRepositoryMock
            .Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);
        _sessionServiceMock
            .Setup(x => x.ChangeTenantAsync(
                sessionId,
                userId,
                targetTenantId,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        _jwtTokenServiceMock
            .Setup(x => x.GenerateToken(userId, targetTenantId, Role.Administrator, sessionId))
            .Returns("session-bound-jwt");

        // Act
        SwitchTenantResponse response = await _handler.Handle(command, CancellationToken.None);

        // Assert
        Assert.Equal("session-bound-jwt", response.AccessToken);
        _sessionServiceMock.Verify(
            x => x.ChangeTenantAsync(
                sessionId,
                userId,
                targetTenantId,
                It.IsAny<CancellationToken>()),
            Times.Once);
        _transactionMock.Verify(t => t.CommitAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_WhenSessionTenantChangeFails_RollsBackAndDoesNotGenerateToken()
    {
        // Arrange
        Guid userId = Guid.NewGuid();
        Guid targetTenantId = Guid.NewGuid();
        Guid sessionId = Guid.NewGuid();

        User user = new User
        {
            Id = userId,
            Email = "test@example.com",
            ExternalId = "test@example.com",
            IdentityProvider = "Local",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        TenantMembership targetMembership = new TenantMembership
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            TenantId = targetTenantId,
            Role = Role.Administrator,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        SwitchTenantCommand command = new SwitchTenantCommand
        {
            UserId = userId,
            TargetTenantId = targetTenantId,
            SessionId = sessionId,
        };

        _membershipRepositoryMock
            .Setup(x => x.FindActiveByUserAndTenantAsync(userId, targetTenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(targetMembership);
        _userRepositoryMock
            .Setup(x => x.FindByIdAsync(userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        _userRepositoryMock
            .Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);
        _sessionServiceMock
            .Setup(x => x.ChangeTenantAsync(
                sessionId,
                userId,
                targetTenantId,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        // Act
        AppException exception = await Assert.ThrowsAsync<AppException>(
            () => _handler.Handle(command, CancellationToken.None));

        // Assert
        Assert.Equal(IdentityErrorCodes.SessionInvalid, exception.Code);
        _transactionMock.Verify(t => t.RollbackAsync(It.IsAny<CancellationToken>()), Times.Once);
        _transactionMock.Verify(t => t.CommitAsync(It.IsAny<CancellationToken>()), Times.Never);
        _jwtTokenServiceMock.Verify(
            x => x.GenerateToken(
                It.IsAny<Guid>(),
                It.IsAny<Guid?>(),
                It.IsAny<Role?>(),
                It.IsAny<Guid?>()),
            Times.Never);
    }
}
