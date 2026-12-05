using Delobytes.App.Backend.Identity.Application.Commands;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Domain.Entities;
using Delobytes.App.Backend.Tests.TestSupport;
using FluentAssertions;
using MediatR;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Tests.Application.Identity;

public class ResetPasswordCommandHandlerTests
{
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);

    private readonly Mock<IUserTokenRepository> _tokenRepository = new();
    private readonly Mock<IUserTokenHasher> _tokenHasher = new();
    private readonly Mock<IPasswordHasher> _passwordHasher = new();
    private readonly Mock<ITokenValidityCache> _tokenValidityCache = new();
    private readonly ResetPasswordCommandHandler _handler;

    public ResetPasswordCommandHandlerTests()
    {
        _tokenHasher.Setup(h => h.Hash("raw-token")).Returns("hashed-token");

        _handler = new ResetPasswordCommandHandler(
            _tokenRepository.Object,
            _tokenHasher.Object,
            _passwordHasher.Object,
            _tokenValidityCache.Object,
            new FixedTimeProvider(Now));
    }

    private static User BuildUser(bool isActive = true)
        => new User
        {
            Id = Guid.NewGuid(),
            Email = "user@example.com",
            NormalizedEmail = "user@example.com",
            ExternalId = "user@example.com",
            IdentityProvider = "Local",
            PasswordHash = "old-hash",
            IsActive = isActive,
            EmailConfirmed = false,
            CreatedAt = Now.AddDays(-1),
        };

    private static UserToken BuildToken(
        User user,
        DateTimeOffset? expiresAt = null,
        DateTimeOffset? consumedAt = null)
        => new UserToken
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            Purpose = UserTokenPurpose.PasswordReset,
            TokenHash = "hashed-token",
            CreatedAt = Now.AddMinutes(-5),
            ExpiresAt = expiresAt ?? Now.AddMinutes(55),
            ConsumedAt = consumedAt,
            User = user,
        };

    private Task<Unit> HandleAsync(string token = "raw-token", string password = "NewPassword123!")
        => _handler.Handle(
            new ResetPasswordCommand { Token = token, NewPassword = password },
            CancellationToken.None);

    [Fact]
    public async Task Handle_ValidToken_ChangesPasswordConfirmsAddressRevokesSessionsAndConsumesToken()
    {
        // Arrange
        User user = BuildUser();
        UserToken token = BuildToken(user);

        _tokenRepository
            .Setup(r => r.FindByHashAsync("hashed-token", It.IsAny<CancellationToken>()))
            .ReturnsAsync(token);
        _tokenRepository
            .Setup(r => r.GetActiveAsync(user.Id, UserTokenPurpose.PasswordReset, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { token });
        _passwordHasher
            .Setup(h => h.Hash("NewPassword123!"))
            .Returns("new-hash");

        // Act
        await HandleAsync();

        // Assert
        user.PasswordHash.Should().Be("new-hash");
        user.TokensValidAfter.Should().Be(Now);
        user.EmailConfirmed.Should().BeTrue();
        user.EmailConfirmedAt.Should().Be(Now);
        token.ConsumedAt.Should().Be(Now);

        _tokenRepository.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        _tokenValidityCache.Verify(c => c.Invalidate(user.Id), Times.Once);
    }

    [Fact]
    public async Task Handle_ConsumedToken_ThrowsTokenInvalid()
    {
        // Arrange
        User user = BuildUser();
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
    public async Task Handle_AccountWithoutPassword_ThrowsTokenInvalid()
    {
        // Arrange
        User user = BuildUser();
        user.PasswordHash = null;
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
    public void Validator_WeakPassword_FailsValidation()
    {
        // Arrange
        ResetPasswordCommandValidator validator = new();

        // Act
        FluentValidation.Results.ValidationResult result = validator.Validate(
            new ResetPasswordCommand { Token = "raw-token", NewPassword = string.Empty });

        // Assert
        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == nameof(ResetPasswordCommand.NewPassword));
    }

    [Fact]
    public void Handler_DoesNotDependOnEmailOutbox()
    {
        // Arrange & Act
        Type[] parameterTypes = typeof(ResetPasswordCommandHandler)
            .GetConstructors()
            .Single()
            .GetParameters()
            .Select(p => p.ParameterType)
            .ToArray();

        // Assert: Q7 forbids a "your password was changed" notification in this iteration.
        parameterTypes.Should().NotContain(typeof(Delobytes.App.Backend.Contracts.Notifications.IEmailOutbox));
    }
}
