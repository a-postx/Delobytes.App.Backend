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

public class RegisterCommandHandlerTests
{
    private const string LocalProvider = "Local";

    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);

    private readonly Mock<IUserRepository> _userRepository = new();
    private readonly Mock<IPasswordHasher> _passwordHasher = new();
    private readonly Mock<IUserSessionIssuer> _sessionIssuer = new();
    private readonly Mock<IUserTokenRepository> _tokenRepository = new();
    private readonly Mock<IUserTokenHasher> _tokenHasher = new();
    private readonly Mock<IEmailOutbox> _emailOutbox = new();
    private readonly RegisterCommandHandler _handler;

    public RegisterCommandHandlerTests()
    {
        _tokenHasher.Setup(h => h.Generate()).Returns("raw-token");
        _tokenHasher.Setup(h => h.Hash("raw-token")).Returns("hashed-token");
        _tokenRepository
            .Setup(r => r.GetActiveAsync(It.IsAny<Guid>(), It.IsAny<UserTokenPurpose>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<UserToken>());

        _handler = new RegisterCommandHandler(
            _userRepository.Object,
            _passwordHasher.Object,
            _sessionIssuer.Object,
            _tokenRepository.Object,
            _tokenHasher.Object,
            _emailOutbox.Object,
            Microsoft.Extensions.Options.Options.Create(new IdentityOptions()),
            new FixedTimeProvider(Now),
            NullLogger<RegisterCommandHandler>.Instance);
    }

    [Fact]
    public async Task Handle_NewAddress_CreatesUnconfirmedUserWithTokenAndEmail()
    {
        // Arrange
        string email = "new@example.com";
        User? addedUser = null;

        _userRepository
            .Setup(r => r.FindByEmailAsync(email, LocalProvider, It.IsAny<CancellationToken>()))
            .ReturnsAsync((User?)null);
        _userRepository
            .Setup(r => r.Add(It.IsAny<User>()))
            .Callback<User>(user => addedUser = user);
        _passwordHasher
            .Setup(h => h.Hash("Secret123!"))
            .Returns("bcrypt-hash");
        _sessionIssuer
            .Setup(s => s.IssueAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((User user, CancellationToken _) => new LoginResponse
            {
                UserId = user.Id,
                AccessToken = "setup-token",
                RequiresTenantSetup = true,
            });

        // Act
        RegisterResponse response = await _handler.Handle(
            new RegisterCommand { Email = email, Password = "Secret123!", DisplayName = "Иван" },
            CancellationToken.None);

        // Assert
        addedUser.Should().NotBeNull();
        addedUser!.EmailConfirmed.Should().BeFalse();
        addedUser.EmailConfirmedAt.Should().BeNull();
        addedUser.CreatedAt.Should().Be(Now);

        response.AccessToken.Should().Be("setup-token");
        response.UserId.Should().Be(addedUser.Id);
        response.Success.Should().BeTrue();
        response.RequiresTenantSetup.Should().BeTrue();
        response.EmailConfirmationRequired.Should().BeTrue();

        _userRepository.Verify(r => r.Add(It.IsAny<User>()), Times.Once);
        _tokenRepository.Verify(r => r.Add(It.Is<UserToken>(t =>
            t.UserId == addedUser.Id
            && t.Purpose == UserTokenPurpose.EmailConfirmation
            && t.TokenHash == "hashed-token")), Times.Once);
        _tokenRepository.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        _emailOutbox.Verify(o => o.EnqueueAsync(
            It.Is<EmailRequest>(e =>
                e.Purpose == EmailPurpose.EmailConfirmation
                && e.ToEmail == email
                && e.Data["token"] == "raw-token"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_ConfirmedExistingAccount_ThrowsConflictWithoutEnqueue()
    {
        // Arrange
        string email = "taken@example.com";
        User existing = new User
        {
            Id = Guid.NewGuid(),
            Email = email,
            ExternalId = email,
            IdentityProvider = LocalProvider,
            EmailConfirmed = true,
            IsActive = true,
        };

        _userRepository
            .Setup(r => r.FindByEmailAsync(email, LocalProvider, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existing);

        // Act
        Func<Task> act = async () => await _handler.Handle(
            new RegisterCommand { Email = email, Password = "Secret123!" },
            CancellationToken.None);

        // Assert
        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(IdentityErrorCodes.EmailAlreadyExists);

        _userRepository.Verify(r => r.Add(It.IsAny<User>()), Times.Never);
        _emailOutbox.Verify(o => o.EnqueueAsync(It.IsAny<EmailRequest>(), It.IsAny<CancellationToken>()), Times.Never);
        _passwordHasher.Verify(h => h.Hash(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task Handle_UnconfirmedExistingAccount_DoesNotTakeOverAndReissuesConfirmation()
    {
        // Arrange
        string email = "pending@example.com";
        DateTimeOffset previousCreatedAt = Now.AddHours(-2);

        User existing = new User
        {
            Id = Guid.NewGuid(),
            Email = email,
            ExternalId = email,
            IdentityProvider = LocalProvider,
            PasswordHash = "original-hash",
            EmailConfirmed = false,
            CreatedAt = Now.AddDays(-1),
            IsActive = true,
        };

        UserToken previous = new UserToken
        {
            Id = Guid.NewGuid(),
            UserId = existing.Id,
            Purpose = UserTokenPurpose.EmailConfirmation,
            TokenHash = "previous-hash",
            CreatedAt = previousCreatedAt,
            ExpiresAt = previousCreatedAt.AddHours(24),
        };

        _userRepository
            .Setup(r => r.FindByEmailAsync(email, LocalProvider, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existing);
        _tokenRepository
            .Setup(r => r.GetActiveAsync(existing.Id, UserTokenPurpose.EmailConfirmation, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { previous });

        // Act
        RegisterResponse response = await _handler.Handle(
            new RegisterCommand { Email = email, Password = "NewPassword123!" },
            CancellationToken.None);

        // Assert
        response.AccessToken.Should().BeNull();
        response.UserId.Should().BeNull();
        response.EmailConfirmationRequired.Should().BeTrue();
        response.Success.Should().BeTrue();

        // The submitted password must not replace the one already stored for the account.
        existing.PasswordHash.Should().Be("original-hash");
        _passwordHasher.Verify(h => h.Hash(It.IsAny<string>()), Times.Never);

        previous.ConsumedAt.Should().Be(Now);
        _tokenRepository.Verify(r => r.Add(It.Is<UserToken>(t =>
            t.UserId == existing.Id && t.TokenHash == "hashed-token")), Times.Once);
        _emailOutbox.Verify(o => o.EnqueueAsync(
            It.Is<EmailRequest>(e => e.Purpose == EmailPurpose.EmailConfirmation),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_UnconfirmedExistingInsideCooldown_SendsNothingNew()
    {
        // Arrange
        string email = "cooldown@example.com";

        User existing = new User
        {
            Id = Guid.NewGuid(),
            Email = email,
            ExternalId = email,
            IdentityProvider = LocalProvider,
            PasswordHash = "original-hash",
            EmailConfirmed = false,
            CreatedAt = Now.AddDays(-1),
            IsActive = true,
        };

        UserToken recent = new UserToken
        {
            Id = Guid.NewGuid(),
            UserId = existing.Id,
            Purpose = UserTokenPurpose.EmailConfirmation,
            TokenHash = "recent-hash",
            CreatedAt = Now.AddSeconds(-10),
            ExpiresAt = Now.AddHours(24),
        };

        _userRepository
            .Setup(r => r.FindByEmailAsync(email, LocalProvider, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existing);
        _tokenRepository
            .Setup(r => r.GetActiveAsync(existing.Id, UserTokenPurpose.EmailConfirmation, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { recent });

        // Act
        RegisterResponse response = await _handler.Handle(
            new RegisterCommand { Email = email, Password = "Secret123!" },
            CancellationToken.None);

        // Assert
        response.AccessToken.Should().BeNull();
        _tokenRepository.Verify(r => r.Add(It.IsAny<UserToken>()), Times.Never);
        _emailOutbox.Verify(o => o.EnqueueAsync(It.IsAny<EmailRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_EnqueueFailure_StillReturnsSuccessfulRegistration()
    {
        // Arrange
        string email = "outbox-down@example.com";

        _userRepository
            .Setup(r => r.FindByEmailAsync(email, LocalProvider, It.IsAny<CancellationToken>()))
            .ReturnsAsync((User?)null);
        _passwordHasher
            .Setup(h => h.Hash(It.IsAny<string>()))
            .Returns("bcrypt-hash");
        _sessionIssuer
            .Setup(s => s.IssueAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LoginResponse { AccessToken = "setup-token", RequiresTenantSetup = true });
        _emailOutbox
            .Setup(o => o.EnqueueAsync(It.IsAny<EmailRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("outbox unavailable"));

        // Act
        RegisterResponse response = await _handler.Handle(
            new RegisterCommand { Email = email, Password = "Secret123!" },
            CancellationToken.None);

        // Assert
        response.AccessToken.Should().Be("setup-token");
        response.Success.Should().BeTrue();
        _userRepository.Verify(r => r.Add(It.IsAny<User>()), Times.Once);
    }
}
