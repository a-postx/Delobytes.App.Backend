using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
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

public class ForgotPasswordCommandHandlerTests
{
    private const string LocalProvider = "Local";

    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);

    private readonly Mock<IUserRepository> _userRepository = new();
    private readonly Mock<IUserTokenRepository> _tokenRepository = new();
    private readonly Mock<IUserTokenHasher> _tokenHasher = new();
    private readonly Mock<IEmailOutbox> _emailOutbox = new();
    private readonly ForgotPasswordCommandHandler _handler;

    public ForgotPasswordCommandHandlerTests()
    {
        _tokenHasher.Setup(h => h.Generate()).Returns("raw-token");
        _tokenHasher.Setup(h => h.Hash("raw-token")).Returns("hashed-token");
        _tokenRepository
            .Setup(r => r.GetActiveAsync(It.IsAny<Guid>(), It.IsAny<UserTokenPurpose>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<UserToken>());

        _handler = new ForgotPasswordCommandHandler(
            _userRepository.Object,
            _tokenRepository.Object,
            _tokenHasher.Object,
            _emailOutbox.Object,
            Microsoft.Extensions.Options.Options.Create(new IdentityOptions()),
            new FixedTimeProvider(Now),
            NullLogger<ForgotPasswordCommandHandler>.Instance);
    }

    private static User BuildUser()
        => new User
        {
            Id = Guid.NewGuid(),
            Email = "user@example.com",
            NormalizedEmail = "user@example.com",
            ExternalId = "user@example.com",
            IdentityProvider = LocalProvider,
            PasswordHash = "hash",
            EmailConfirmed = true,
            IsActive = true,
            CreatedAt = Now.AddDays(-10),
        };

    private Task<Unit> HandleAsync(string email = "user@example.com")
        => _handler.Handle(new ForgotPasswordCommand { Email = email }, CancellationToken.None);

    [Fact]
    public async Task Handle_LocalAccount_IssuesTokenWithResetLifetimeAndEnqueuesEmail()
    {
        // Arrange
        User user = BuildUser();

        _userRepository
            .Setup(r => r.FindByEmailAsync(It.IsAny<string>(), LocalProvider, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);

        // Act
        await HandleAsync();

        // Assert
        _tokenRepository.Verify(r => r.Add(It.Is<UserToken>(t =>
            t.UserId == user.Id
            && t.Purpose == UserTokenPurpose.PasswordReset
            && t.ExpiresAt == Now.AddMinutes(60))), Times.Once);
        _emailOutbox.Verify(o => o.EnqueueAsync(
            It.Is<EmailRequest>(e =>
                e.Purpose == EmailPurpose.PasswordReset
                && e.ToEmail == "user@example.com"
                && e.Data["token"] == "raw-token"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_UnknownAddress_SendsNothing()
    {
        // Arrange
        _userRepository
            .Setup(r => r.FindByEmailAsync(It.IsAny<string>(), LocalProvider, It.IsAny<CancellationToken>()))
            .ReturnsAsync((User?)null);

        // Act
        await HandleAsync("missing@example.com");

        // Assert
        _tokenRepository.Verify(r => r.Add(It.IsAny<UserToken>()), Times.Never);
        _emailOutbox.Verify(o => o.EnqueueAsync(It.IsAny<EmailRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_OAuthOnlyAccount_SendsNothing()
    {
        // Arrange: the handler looks up the local provider only, so an external-only account
        // looks like an unknown address and stays neutral.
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
    public async Task Handle_InsideCooldown_DoesNotIssueSecondToken()
    {
        // Arrange
        User user = BuildUser();

        _userRepository
            .Setup(r => r.FindByEmailAsync(It.IsAny<string>(), LocalProvider, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);
        _tokenRepository
            .Setup(r => r.GetActiveAsync(user.Id, UserTokenPurpose.PasswordReset, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new UserToken
                {
                    Id = Guid.NewGuid(),
                    UserId = user.Id,
                    Purpose = UserTokenPurpose.PasswordReset,
                    TokenHash = "recent-hash",
                    CreatedAt = Now.AddSeconds(-30),
                    ExpiresAt = Now.AddMinutes(30),
                },
            });

        // Act
        await HandleAsync();

        // Assert
        _tokenRepository.Verify(r => r.Add(It.IsAny<UserToken>()), Times.Never);
        _emailOutbox.Verify(o => o.EnqueueAsync(It.IsAny<EmailRequest>(), It.IsAny<CancellationToken>()), Times.Never);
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
    }
}
