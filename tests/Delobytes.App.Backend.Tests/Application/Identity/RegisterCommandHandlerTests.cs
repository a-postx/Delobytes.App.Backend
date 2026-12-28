using Delobytes.App.Backend.Contracts.Notifications;
using Delobytes.App.Backend.Identity.Application.Commands;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Application.Options;
using Delobytes.App.Backend.Identity.Domain.Constants;
using Delobytes.App.Backend.Identity.Domain.Entities;
using Delobytes.Testing;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Delobytes.App.Backend.Tests.Application.Identity;

public class RegisterCommandHandlerTests
{
    private const string LocalProvider = "Local";

    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);

    private readonly Mock<IUserRepository> _userRepository = new();
    private readonly Mock<IPasswordHasher> _passwordHasher = new();
    private readonly Mock<IUserTokenRepository> _tokenRepository = new();
    private readonly Mock<IUserTokenHasher> _tokenHasher = new();
    private readonly Mock<IUserLegalAcceptanceRepository> _acceptanceRepository = new();
    private readonly List<UserLegalAcceptance> _addedAcceptances = new();
    private readonly Mock<IEmailOutbox> _emailOutbox = new();
    private readonly RegisterCommandHandler _handler;

    private static RegisterCommand BuildCommand(
        string email,
        string password = "Secret123!",
        string? displayName = null)
    {
        return new RegisterCommand
        {
            Email = email,
            Password = password,
            DisplayName = displayName,
        };
    }

    public RegisterCommandHandlerTests()
    {
        _tokenHasher.Setup(h => h.Generate()).Returns("raw-token");
        _tokenHasher.Setup(h => h.Hash("raw-token")).Returns("hashed-token");
        _tokenRepository
            .Setup(r => r.GetActiveAsync(It.IsAny<Guid>(), It.IsAny<UserTokenPurpose>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<UserToken>());
        _userRepository
            .Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);
        _acceptanceRepository
            .Setup(repository => repository.Add(It.IsAny<UserLegalAcceptance>()))
            .Callback<UserLegalAcceptance>(acceptance => _addedAcceptances.Add(acceptance));

        _handler = new RegisterCommandHandler(
            _userRepository.Object,
            _passwordHasher.Object,
            _tokenRepository.Object,
            _tokenHasher.Object,
            _acceptanceRepository.Object,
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

        // Act
        RegisterResponse response = await _handler.Handle(
            BuildCommand(email, displayName: "Иван"),
            CancellationToken.None);

        // Assert
        addedUser.Should().NotBeNull();
        addedUser!.EmailConfirmed.Should().BeFalse();
        addedUser.EmailConfirmedAt.Should().BeNull();
        addedUser.CreatedAt.Should().Be(Now);
        addedUser.PasswordHash.Should().Be("bcrypt-hash");

        response.AccessToken.Should().BeNull();
        response.UserId.Should().BeNull();
        response.Success.Should().BeTrue();
        response.RequiresTenantSetup.Should().BeFalse();
        response.EmailConfirmationRequired.Should().BeTrue();

        _userRepository.Verify(r => r.Add(It.IsAny<User>()), Times.Once);
        _userRepository.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        UserLegalAcceptance acceptance = Assert.Single(_addedAcceptances);
        acceptance.Id.Should().NotBeEmpty();
        acceptance.UserId.Should().Be(addedUser.Id);
        acceptance.OfferVersion.Should().Be(LegalDocumentVersions.Offer);
        acceptance.PrivacyPolicyVersion.Should().Be(LegalDocumentVersions.PrivacyPolicy);
        acceptance.AcceptedAt.Should().Be(Now);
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
    public async Task Handle_ConfirmedExistingAccount_ReturnsSameResponseWithoutEnqueueOrCreate()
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
        RegisterResponse response = await _handler.Handle(
            BuildCommand(email),
            CancellationToken.None);

        // Assert
        response.AccessToken.Should().BeNull();
        response.UserId.Should().BeNull();
        response.Success.Should().BeTrue();
        response.RequiresTenantSetup.Should().BeFalse();
        response.EmailConfirmationRequired.Should().BeTrue();

        _userRepository.Verify(r => r.Add(It.IsAny<User>()), Times.Never);
        _userRepository.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        _acceptanceRepository.Verify(repository => repository.Add(It.IsAny<UserLegalAcceptance>()), Times.Never);
        _emailOutbox.Verify(o => o.EnqueueAsync(It.IsAny<EmailRequest>(), It.IsAny<CancellationToken>()), Times.Never);
        _passwordHasher.Verify(h => h.Hash("Secret123!"), Times.Once);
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
            BuildCommand(email, "NewPassword123!"),
            CancellationToken.None);

        // Assert
        response.AccessToken.Should().BeNull();
        response.UserId.Should().BeNull();
        response.RequiresTenantSetup.Should().BeFalse();
        response.EmailConfirmationRequired.Should().BeTrue();
        response.Success.Should().BeTrue();

        // The submitted password must not replace the one already stored for the account.
        existing.PasswordHash.Should().Be("original-hash");
        _passwordHasher.Verify(h => h.Hash("NewPassword123!"), Times.Once);

        previous.ConsumedAt.Should().Be(Now);
        _acceptanceRepository.Verify(repository => repository.Add(It.IsAny<UserLegalAcceptance>()), Times.Never);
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
            BuildCommand(email),
            CancellationToken.None);

        // Assert
        response.AccessToken.Should().BeNull();
        response.UserId.Should().BeNull();
        response.Success.Should().BeTrue();
        response.RequiresTenantSetup.Should().BeFalse();
        response.EmailConfirmationRequired.Should().BeTrue();
        _tokenRepository.Verify(r => r.Add(It.IsAny<UserToken>()), Times.Never);
        _emailOutbox.Verify(o => o.EnqueueAsync(It.IsAny<EmailRequest>(), It.IsAny<CancellationToken>()), Times.Never);
        _passwordHasher.Verify(h => h.Hash("Secret123!"), Times.Once);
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
        _emailOutbox
            .Setup(o => o.EnqueueAsync(It.IsAny<EmailRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("outbox unavailable"));

        // Act
        RegisterResponse response = await _handler.Handle(
            BuildCommand(email),
            CancellationToken.None);

        // Assert
        response.AccessToken.Should().BeNull();
        response.UserId.Should().BeNull();
        response.Success.Should().BeTrue();
        response.EmailConfirmationRequired.Should().BeTrue();
        _userRepository.Verify(r => r.Add(It.IsAny<User>()), Times.Once);
        _userRepository.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }
}
