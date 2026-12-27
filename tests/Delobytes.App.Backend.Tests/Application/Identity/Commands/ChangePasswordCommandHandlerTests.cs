using Delobytes.App.Backend.Identity.Application.Commands;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Domain.Entities;
using Delobytes.Testing;
using FluentAssertions;
using Moq;

namespace Delobytes.App.Backend.Tests.Application.Identity.Commands;

/// <summary>
/// Tests for ChangePasswordCommandHandler.
/// </summary>
public class ChangePasswordCommandHandlerTests
{
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 11, 23, 12, 0, 0, TimeSpan.Zero);

    private readonly Mock<IUserRepository> _userRepository = new();
    private readonly Mock<IPasswordHasher> _passwordHasher = new();
    private readonly Mock<IUserAuthorizationCache> _authorizationCache = new();
    private readonly Mock<ISessionService> _sessionService = new();
    private readonly Mock<IIdentityTransactionFactory> _transactionFactory = new();
    private readonly Mock<IIdentityTransaction> _transaction = new();
    private readonly ChangePasswordCommandHandler _handler;

    public ChangePasswordCommandHandlerTests()
    {
        _transactionFactory
            .Setup(factory => factory.BeginAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(_transaction.Object);

        _handler = new ChangePasswordCommandHandler(
            _userRepository.Object,
            _passwordHasher.Object,
            _authorizationCache.Object,
            _sessionService.Object,
            _transactionFactory.Object,
            new FixedTimeProvider(Now));
    }

    private static User BuildUser(string provider = "Local", string? passwordHash = "old-hash", bool isActive = true)
        => new User
        {
            Id = Guid.NewGuid(),
            Email = "user@example.com",
            NormalizedEmail = "user@example.com",
            ExternalId = "user@example.com",
            IdentityProvider = provider,
            PasswordHash = passwordHash,
            IsActive = isActive,
            CreatedAt = Now,
        };

    private static ChangePasswordCommand BuildCommand(Guid userId)
        => new ChangePasswordCommand
        {
            UserId = userId,
            CurrentPassword = "old-password",
            NewPassword = "new-password",
        };

    [Fact]
    public async Task Handle_ValidCurrentPassword_RehashesAndRevokesIssuedTokens()
    {
        // Arrange
        User user = BuildUser();
        ChangePasswordCommand command = BuildCommand(user.Id);

        _userRepository
            .Setup(r => r.FindByIdAsync(user.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);

        _passwordHasher
            .Setup(h => h.Verify(command.CurrentPassword, "old-hash"))
            .Returns(true);

        _passwordHasher
            .Setup(h => h.Hash(command.NewPassword))
            .Returns("new-hash");

        _userRepository
            .Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        // Act
        await _handler.Handle(command, CancellationToken.None);

        // Assert
        user.PasswordHash.Should().Be("new-hash");
        user.TokensValidAfter.Should().Be(Now);

        _userRepository.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        _transaction.Verify(t => t.CommitAsync(It.IsAny<CancellationToken>()), Times.Once);
        _authorizationCache.Verify(c => c.InvalidateUser(user.Id), Times.Once);
        _sessionService.Verify(
            s => s.RevokeAllForUserAsync(user.Id, "password_changed", It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_SessionRevocationFails_RollsBackAndDoesNotInvalidateCache()
    {
        // Arrange
        User user = BuildUser();
        ChangePasswordCommand command = BuildCommand(user.Id);

        _userRepository
            .Setup(r => r.FindByIdAsync(user.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        _passwordHasher
            .Setup(h => h.Verify(command.CurrentPassword, "old-hash"))
            .Returns(true);
        _passwordHasher
            .Setup(h => h.Hash(command.NewPassword))
            .Returns("new-hash");
        _userRepository
            .Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);
        _sessionService
            .Setup(s => s.RevokeAllForUserAsync(user.Id, "password_changed", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Simulated revocation failure."));

        // Act
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _handler.Handle(command, CancellationToken.None));

        // Assert
        _transaction.Verify(t => t.RollbackAsync(It.IsAny<CancellationToken>()), Times.Once);
        _transaction.Verify(t => t.CommitAsync(It.IsAny<CancellationToken>()), Times.Never);
        _authorizationCache.Verify(c => c.InvalidateUser(It.IsAny<Guid>()), Times.Never);
    }

    [Fact]
    public async Task Handle_WrongCurrentPassword_ReturnsValidationErrorAndChangesNothing()
    {
        // Arrange
        User user = BuildUser();
        ChangePasswordCommand command = BuildCommand(user.Id);

        _userRepository
            .Setup(r => r.FindByIdAsync(user.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);

        _passwordHasher
            .Setup(h => h.Verify(command.CurrentPassword, "old-hash"))
            .Returns(false);

        // Act
        AppException exception = await Assert.ThrowsAsync<AppException>(
            () => _handler.Handle(command, CancellationToken.None));

        // Assert
        exception.Code.Should().Be(ErrorCodes.Common.ValidationFailed);
        user.PasswordHash.Should().Be("old-hash");
        user.TokensValidAfter.Should().BeNull();

        _passwordHasher.Verify(h => h.Hash(It.IsAny<string>()), Times.Never);
        _userRepository.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        _authorizationCache.Verify(c => c.InvalidateUser(It.IsAny<Guid>()), Times.Never);
    }

    [Fact]
    public async Task Handle_UserNotFound_ThrowsUnauthorized()
    {
        // Arrange
        ChangePasswordCommand command = BuildCommand(Guid.NewGuid());

        _userRepository
            .Setup(r => r.FindByIdAsync(command.UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((User?)null);

        // Act & Assert
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _handler.Handle(command, CancellationToken.None));
    }

    [Fact]
    public async Task Handle_ExternalUserWithoutPassword_ReturnsValidationError()
    {
        // Arrange
        User user = BuildUser(provider: "YandexID", passwordHash: null);
        ChangePasswordCommand command = BuildCommand(user.Id);

        _userRepository
            .Setup(r => r.FindByIdAsync(user.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);

        // Act
        AppException exception = await Assert.ThrowsAsync<AppException>(
            () => _handler.Handle(command, CancellationToken.None));

        // Assert
        exception.Code.Should().Be(ErrorCodes.Common.ValidationFailed);
        _passwordHasher.Verify(h => h.Verify(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        _userRepository.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }
}
