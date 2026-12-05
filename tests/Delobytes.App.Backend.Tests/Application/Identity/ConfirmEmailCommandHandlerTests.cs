using Delobytes.App.Backend.Identity.Application.Commands;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Domain.Entities;
using Delobytes.App.Backend.Tests.TestSupport;
using FluentAssertions;
using MediatR;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Tests.Application.Identity;

public class ConfirmEmailCommandHandlerTests
{
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);

    private readonly Mock<IUserTokenRepository> _tokenRepository = new();
    private readonly Mock<IUserTokenHasher> _tokenHasher = new();
    private readonly ConfirmEmailCommandHandler _handler;

    public ConfirmEmailCommandHandlerTests()
    {
        _tokenHasher.Setup(h => h.Hash("raw-token")).Returns("hashed-token");

        _handler = new ConfirmEmailCommandHandler(
            _tokenRepository.Object,
            _tokenHasher.Object,
            new FixedTimeProvider(Now));
    }

    private static User BuildUser(bool isActive = true, bool emailConfirmed = false)
        => new User
        {
            Id = Guid.NewGuid(),
            Email = "user@example.com",
            NormalizedEmail = "user@example.com",
            ExternalId = "user@example.com",
            IdentityProvider = "Local",
            PasswordHash = "hash",
            IsActive = isActive,
            EmailConfirmed = emailConfirmed,
            CreatedAt = Now.AddDays(-1),
        };

    private static UserToken BuildToken(
        User user,
        UserTokenPurpose purpose = UserTokenPurpose.EmailConfirmation,
        DateTimeOffset? expiresAt = null,
        DateTimeOffset? consumedAt = null)
        => new UserToken
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            Purpose = purpose,
            TokenHash = "hashed-token",
            CreatedAt = Now.AddMinutes(-5),
            ExpiresAt = expiresAt ?? Now.AddHours(1),
            ConsumedAt = consumedAt,
            User = user,
        };

    private Task<Unit> HandleAsync()
        => _handler.Handle(new ConfirmEmailCommand { Token = "raw-token" }, CancellationToken.None);

    [Fact]
    public async Task Handle_ValidToken_ConfirmsUserConsumesTokenAndSupersedesSiblings()
    {
        // Arrange
        User user = BuildUser();
        UserToken token = BuildToken(user);
        UserToken sibling = new UserToken
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            Purpose = UserTokenPurpose.EmailConfirmation,
            TokenHash = "sibling-hash",
            CreatedAt = Now.AddMinutes(-10),
            ExpiresAt = Now.AddHours(1),
        };

        _tokenRepository
            .Setup(r => r.FindByHashAsync("hashed-token", It.IsAny<CancellationToken>()))
            .ReturnsAsync(token);
        _tokenRepository
            .Setup(r => r.GetActiveAsync(user.Id, UserTokenPurpose.EmailConfirmation, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { token, sibling });

        // Act
        await HandleAsync();

        // Assert
        user.EmailConfirmed.Should().BeTrue();
        user.EmailConfirmedAt.Should().Be(Now);
        token.ConsumedAt.Should().Be(Now);
        sibling.ConsumedAt.Should().Be(Now);
        _tokenRepository.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_UnknownToken_ThrowsTokenInvalid()
    {
        // Arrange
        _tokenRepository
            .Setup(r => r.FindByHashAsync("hashed-token", It.IsAny<CancellationToken>()))
            .ReturnsAsync((UserToken?)null);

        // Act
        Func<Task> act = async () => await HandleAsync();

        // Assert
        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(IdentityErrorCodes.TokenInvalid);
    }

    [Fact]
    public async Task Handle_ExpiredToken_ThrowsTokenInvalid()
    {
        // Arrange
        User user = BuildUser();
        UserToken token = BuildToken(user, expiresAt: Now.AddSeconds(-1));

        _tokenRepository
            .Setup(r => r.FindByHashAsync("hashed-token", It.IsAny<CancellationToken>()))
            .ReturnsAsync(token);

        // Act
        Func<Task> act = async () => await HandleAsync();

        // Assert
        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(IdentityErrorCodes.TokenInvalid);
    }

    [Fact]
    public async Task Handle_ResetTokenPresentedAsConfirmation_ThrowsTokenInvalid()
    {
        // Arrange
        User user = BuildUser();
        UserToken token = BuildToken(user, purpose: UserTokenPurpose.PasswordReset);

        _tokenRepository
            .Setup(r => r.FindByHashAsync("hashed-token", It.IsAny<CancellationToken>()))
            .ReturnsAsync(token);

        // Act
        Func<Task> act = async () => await HandleAsync();

        // Assert
        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(IdentityErrorCodes.TokenInvalid);
    }

    [Fact]
    public async Task Handle_InactiveUser_ThrowsTokenInvalid()
    {
        // Arrange
        User user = BuildUser(isActive: false);
        UserToken token = BuildToken(user);

        _tokenRepository
            .Setup(r => r.FindByHashAsync("hashed-token", It.IsAny<CancellationToken>()))
            .ReturnsAsync(token);

        // Act
        Func<Task> act = async () => await HandleAsync();

        // Assert
        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(IdentityErrorCodes.TokenInvalid);
    }

    [Fact]
    public async Task Handle_SecondUseAfterConfirmation_ReturnsSuccess()
    {
        // Arrange
        User user = BuildUser(emailConfirmed: true);
        UserToken token = BuildToken(user, consumedAt: Now.AddMinutes(-1));

        _tokenRepository
            .Setup(r => r.FindByHashAsync("hashed-token", It.IsAny<CancellationToken>()))
            .ReturnsAsync(token);

        // Act
        await HandleAsync();

        // Assert
        _tokenRepository.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_SecondUseWithoutConfirmation_ThrowsTokenInvalid()
    {
        // Arrange
        User user = BuildUser(emailConfirmed: false);
        UserToken token = BuildToken(user, consumedAt: Now.AddMinutes(-1));

        _tokenRepository
            .Setup(r => r.FindByHashAsync("hashed-token", It.IsAny<CancellationToken>()))
            .ReturnsAsync(token);

        // Act
        Func<Task> act = async () => await HandleAsync();

        // Assert
        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(IdentityErrorCodes.TokenInvalid);
    }
}
