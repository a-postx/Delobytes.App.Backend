using Delobytes.App.Backend.Contracts.Notifications;
using Delobytes.App.Backend.Identity.Application.Commands;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Application.Options;
using Delobytes.App.Backend.Identity.Domain.Entities;
using Delobytes.App.Backend.Tests.TestSupport;
using FluentAssertions;
using MediatR;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Tests.Application.Identity;

public class ResendEmailConfirmationCommandHandlerTests
{
    private const string LocalProvider = "Local";

    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);

    private readonly Mock<IUserRepository> _userRepository = new();
    private readonly Mock<IUserTokenRepository> _tokenRepository = new();
    private readonly Mock<IUserTokenHasher> _tokenHasher = new();
    private readonly Mock<IEmailOutbox> _emailOutbox = new();
    private readonly ResendEmailConfirmationCommandHandler _handler;

    public ResendEmailConfirmationCommandHandlerTests()
    {
        _tokenHasher.Setup(h => h.Generate()).Returns("raw-token");
        _tokenHasher.Setup(h => h.Hash("raw-token")).Returns("hashed-token");
        _tokenRepository
            .Setup(r => r.GetActiveAsync(It.IsAny<Guid>(), It.IsAny<UserTokenPurpose>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<UserToken>());

        _handler = new ResendEmailConfirmationCommandHandler(
            _userRepository.Object,
            _tokenRepository.Object,
            _tokenHasher.Object,
            _emailOutbox.Object,
            Microsoft.Extensions.Options.Options.Create(new IdentityOptions()),
            new FixedTimeProvider(Now),
            NullLogger<ResendEmailConfirmationCommandHandler>.Instance);
    }

    private static User BuildUser(bool emailConfirmed = false, bool isActive = true)
        => new User
        {
            Id = Guid.NewGuid(),
            Email = "user@example.com",
            NormalizedEmail = "user@example.com",
            ExternalId = "user@example.com",
            IdentityProvider = LocalProvider,
            PasswordHash = "hash",
            EmailConfirmed = emailConfirmed,
            IsActive = isActive,
            CreatedAt = Now.AddDays(-1),
        };

    private Task<Unit> HandleAsync(string email = "user@example.com")
        => _handler.Handle(new ResendEmailConfirmationCommand { Email = email }, CancellationToken.None);

    [Fact]
    public async Task Handle_UnknownAddress_SendsNothing()
    {
        // Arrange
        _userRepository
            .Setup(r => r.FindByEmailAsync(It.IsAny<string>(), LocalProvider, It.IsAny<CancellationToken>()))
            .ReturnsAsync((User?)null);

        // Act
        await HandleAsync();

        // Assert
        _tokenRepository.Verify(r => r.Add(It.IsAny<UserToken>()), Times.Never);
        _emailOutbox.Verify(o => o.EnqueueAsync(It.IsAny<EmailRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_AlreadyConfirmedAccount_SendsNothing()
    {
        // Arrange
        _userRepository
            .Setup(r => r.FindByEmailAsync(It.IsAny<string>(), LocalProvider, It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildUser(emailConfirmed: true));

        // Act
        await HandleAsync();

        // Assert
        _tokenRepository.Verify(r => r.Add(It.IsAny<UserToken>()), Times.Never);
        _emailOutbox.Verify(o => o.EnqueueAsync(It.IsAny<EmailRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_InsideCooldown_SendsNothing()
    {
        // Arrange
        User user = BuildUser();

        _userRepository
            .Setup(r => r.FindByEmailAsync(It.IsAny<string>(), LocalProvider, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        _tokenRepository
            .Setup(r => r.GetActiveAsync(user.Id, UserTokenPurpose.EmailConfirmation, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new UserToken
                {
                    Id = Guid.NewGuid(),
                    UserId = user.Id,
                    Purpose = UserTokenPurpose.EmailConfirmation,
                    TokenHash = "recent-hash",
                    CreatedAt = Now.AddSeconds(-30),
                    ExpiresAt = Now.AddHours(24),
                },
            });

        // Act
        await HandleAsync();

        // Assert
        _tokenRepository.Verify(r => r.Add(It.IsAny<UserToken>()), Times.Never);
        _emailOutbox.Verify(o => o.EnqueueAsync(It.IsAny<EmailRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_OutsideCooldown_IssuesNewTokenAndSupersedesPrevious()
    {
        // Arrange
        User user = BuildUser();
        UserToken previous = new UserToken
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            Purpose = UserTokenPurpose.EmailConfirmation,
            TokenHash = "previous-hash",
            CreatedAt = Now.AddMinutes(-10),
            ExpiresAt = Now.AddHours(24),
        };

        _userRepository
            .Setup(r => r.FindByEmailAsync(It.IsAny<string>(), LocalProvider, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        _tokenRepository
            .Setup(r => r.GetActiveAsync(user.Id, UserTokenPurpose.EmailConfirmation, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { previous });

        // Act
        await HandleAsync();

        // Assert
        previous.ConsumedAt.Should().Be(Now);
        _tokenRepository.Verify(r => r.Add(It.Is<UserToken>(t => t.TokenHash == "hashed-token")), Times.Once);
        _emailOutbox.Verify(o => o.EnqueueAsync(
            It.Is<EmailRequest>(e =>
                e.Purpose == EmailPurpose.EmailConfirmation
                && e.ToEmail == "user@example.com"
                && e.Data["token"] == "raw-token"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_EnqueueFailure_StillCompletes()
    {
        // Arrange
        User user = BuildUser();

        _userRepository
            .Setup(r => r.FindByEmailAsync(It.IsAny<string>(), LocalProvider, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        _emailOutbox
            .Setup(o => o.EnqueueAsync(It.IsAny<EmailRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("outbox unavailable"));

        // Act
        Unit result = await HandleAsync();

        // Assert
        result.Should().Be(Unit.Value);
        _tokenRepository.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }
}
