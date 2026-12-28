using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Identity.Application.Commands;
using Delobytes.App.Backend.Identity.Application.Errors;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Application.Models;
using Delobytes.App.Backend.Identity.Application.Options;
using Delobytes.App.Backend.Identity.Application.Services;
using Delobytes.App.Backend.Identity.Domain.Constants;
using Delobytes.App.Backend.Identity.Domain.Entities;
using Delobytes.Testing;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Moq;

namespace Delobytes.App.Backend.Tests.Application.Identity.Commands;

/// <summary>
/// Tests for CompleteOAuthCallbackCommandHandler.
/// </summary>
public class CompleteOAuthCallbackCommandHandlerTests
{
    private const string RawState = "raw-state-value";
    private const string BindingToken = "raw-binding-value";
    private const string Code = "auth-code";
    private const string RedirectUri = "https://api.example.test/api/auth/google/callback";
    private const string CodeVerifier = "stored-code-verifier";

    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 26, 10, 0, 0, TimeSpan.Zero);

    private readonly Mock<IUserRepository> _userRepository = new();
    private readonly Mock<IOAuthLoginRepository> _loginRepository = new();
    private readonly Mock<IUserLegalAcceptanceRepository> _acceptanceRepository = new();
    private readonly List<OAuthLoginTicket> _addedTickets = new();
    private readonly List<User> _addedUsers = new();
    private readonly List<UserLegalAcceptance> _addedAcceptances = new();
    private readonly List<string> _authorizedCodes = new();
    private readonly List<string> _authorizedRedirectUris = new();
    private readonly List<string> _authorizedCodeVerifiers = new();

    public CompleteOAuthCallbackCommandHandlerTests()
    {
        _loginRepository
            .Setup(repository => repository.AddTicket(It.IsAny<OAuthLoginTicket>()))
            .Callback<OAuthLoginTicket>(ticket => _addedTickets.Add(ticket));
        _loginRepository
            .Setup(repository => repository.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);
        _userRepository
            .Setup(repository => repository.Add(It.IsAny<User>()))
            .Callback<User>(user => _addedUsers.Add(user));
        _acceptanceRepository
            .Setup(repository => repository.Add(It.IsAny<UserLegalAcceptance>()))
            .Callback<UserLegalAcceptance>(acceptance => _addedAcceptances.Add(acceptance));
    }

    private static OAuthAuthorizationState BuildState(
        string provider = "Google",
        string bindingToken = BindingToken,
        DateTimeOffset? expiresAt = null)
    {
        return new OAuthAuthorizationState
        {
            Id = Guid.NewGuid(),
            StateHash = OAuthPkce.Hash(RawState),
            Provider = provider,
            RedirectUri = RedirectUri,
            CodeVerifier = CodeVerifier,
            BindingHash = OAuthPkce.Hash(bindingToken),
            CreatedAt = Now,
            ExpiresAt = expiresAt ?? Now.AddMinutes(5),
            ConsumedAt = Now,
        };
    }

    private Mock<IOAuthProvider> BuildProvider(
        OAuthProviderKind kind = OAuthProviderKind.Google,
        OAuthUserInfo? userInfo = null,
        bool configured = true)
    {
        Mock<IOAuthProvider> provider = new();
        provider.SetupGet(candidate => candidate.Kind).Returns(kind);
        provider.SetupGet(candidate => candidate.IdentityProviderName).Returns(kind == OAuthProviderKind.Google ? "GoogleID" : "YandexID");
        provider.SetupGet(candidate => candidate.IsConfigured).Returns(configured);
        provider
            .Setup(candidate => candidate.AuthorizeAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .Callback<string, string, string, CancellationToken>((code, redirectUri, codeVerifier, _) =>
            {
                _authorizedCodes.Add(code);
                _authorizedRedirectUris.Add(redirectUri);
                _authorizedCodeVerifiers.Add(codeVerifier);
            })
            .ReturnsAsync(userInfo ?? new OAuthUserInfo
            {
                ExternalId = "google-sub-001",
                Email = "ivan@gmail.com",
                EmailVerified = true,
            });
        return provider;
    }

    private CompleteOAuthCallbackCommandHandler BuildHandler(
        IEnumerable<IOAuthProvider> providers,
        OAuthAuthorizationState? state = null)
    {
        // Mirrors the repository contract: only a state matching the hash, browser binding and
        // provider is consumed; any mismatch leaves it untouched and returns null.
        _loginRepository
            .Setup(repository => repository.ConsumeStateAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .Returns((string stateHash, string bindingHash, string provider, DateTimeOffset _, CancellationToken _) =>
                Task.FromResult(state is not null
                    && state.StateHash == stateHash
                    && string.Equals(state.BindingHash, bindingHash, StringComparison.Ordinal)
                    && string.Equals(state.Provider, provider, StringComparison.Ordinal)
                        ? state
                        : null));

        return new CompleteOAuthCallbackCommandHandler(
            providers,
            _userRepository.Object,
            _loginRepository.Object,
            _acceptanceRepository.Object,
            Microsoft.Extensions.Options.Options.Create(new OAuthOptions()),
            new FixedTimeProvider(Now));
    }

    private static CompleteOAuthCallbackCommand BuildCommand(
        OAuthProviderKind provider = OAuthProviderKind.Google,
        string code = Code,
        string state = RawState,
        string bindingToken = BindingToken)
    {
        return new CompleteOAuthCallbackCommand
        {
            Provider = provider,
            Code = code,
            State = state,
            BindingToken = bindingToken,
        };
    }

    private static User BuildUser(
        string externalId = "google-sub-001",
        string email = "ivan@gmail.com",
        bool isActive = true)
    {
        return new User
        {
            Id = Guid.NewGuid(),
            ExternalId = externalId,
            IdentityProvider = "GoogleID",
            Email = email,
            NormalizedEmail = email,
            IsActive = isActive,
            CreatedAt = Now,
        };
    }

    [Fact]
    public async Task Handle_ExistingUser_ExchangesCodeWithStoredStateAndIssuesTicket()
    {
        // Arrange
        User user = BuildUser();
        _userRepository
            .Setup(repository => repository.FindByExternalIdAsync("google-sub-001", "GoogleID", It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);

        Mock<IOAuthProvider> provider = BuildProvider();
        CompleteOAuthCallbackCommandHandler handler = BuildHandler(new[] { provider.Object }, BuildState());

        // Act
        CompleteOAuthCallbackResponse response = await handler.Handle(BuildCommand(), CancellationToken.None);

        // Assert
        response.Ticket.Should().NotBeNullOrWhiteSpace();
        response.Ticket.Should().HaveLength(43);

        _authorizedCodes.Should().Equal(Code);
        _authorizedRedirectUris.Should().Equal(RedirectUri);
        _authorizedCodeVerifiers.Should().Equal(CodeVerifier);

        OAuthLoginTicket ticket = Assert.Single(_addedTickets);
        ticket.Id.Should().NotBeEmpty();
        ticket.UserId.Should().Be(user.Id);
        ticket.TicketHash.Should().Be(OAuthPkce.Hash(response.Ticket));
        ticket.TicketHash.Should().NotBe(response.Ticket);
        ticket.BindingHash.Should().Be(OAuthPkce.Hash(BindingToken));
        ticket.BindingHash.Should().NotBe(BindingToken);
        ticket.CreatedAt.Should().Be(Now);
        ticket.ExpiresAt.Should().Be(Now.AddSeconds(60));
        ticket.ConsumedAt.Should().BeNull();

        // The provider now confirms the address that was unconfirmed before.
        user.EmailConfirmed.Should().BeTrue();
        user.EmailConfirmedAt.Should().Be(Now);

        _addedUsers.Should().BeEmpty();
        _addedAcceptances.Should().BeEmpty();
        _loginRepository.Verify(
            repository => repository.ConsumeStateAsync(
                OAuthPkce.Hash(RawState),
                OAuthPkce.Hash(BindingToken),
                "Google",
                Now,
                It.IsAny<CancellationToken>()),
            Times.Once);
        _loginRepository.Verify(
            repository => repository.SaveChangesAsync(It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_NewUser_CreatesConfirmedUserAndIssuesTicketForThem()
    {
        // Arrange
        _userRepository
            .Setup(repository => repository.FindByExternalIdAsync("new-sub", "GoogleID", It.IsAny<CancellationToken>()))
            .ReturnsAsync((User?)null);
        _userRepository
            .Setup(repository => repository.FindByEmailAsync("new@googlemail.com", "GoogleID", It.IsAny<CancellationToken>()))
            .ReturnsAsync((User?)null);

        Mock<IOAuthProvider> provider = BuildProvider(
            userInfo: new OAuthUserInfo
            {
                ExternalId = "new-sub",
                Email = "new@googlemail.com",
                EmailVerified = true,
            });
        CompleteOAuthCallbackCommandHandler handler = BuildHandler(new[] { provider.Object }, BuildState());

        // Act
        CompleteOAuthCallbackResponse response = await handler.Handle(BuildCommand(), CancellationToken.None);

        // Assert
        User user = Assert.Single(_addedUsers);
        user.Id.Should().NotBeEmpty();
        user.ExternalId.Should().Be("new-sub");
        user.IdentityProvider.Should().Be("GoogleID");
        user.Email.Should().Be("new@googlemail.com");
        user.NormalizedEmail.Should().Be("new@googlemail.com");
        user.IsActive.Should().BeTrue();
        user.EmailConfirmed.Should().BeTrue();
        user.EmailConfirmedAt.Should().Be(Now);
        user.CreatedAt.Should().Be(Now);

        OAuthLoginTicket ticket = Assert.Single(_addedTickets);
        ticket.UserId.Should().Be(user.Id);
        ticket.TicketHash.Should().Be(OAuthPkce.Hash(response.Ticket));
        ticket.BindingHash.Should().Be(OAuthPkce.Hash(BindingToken));

        UserLegalAcceptance acceptance = Assert.Single(_addedAcceptances);
        acceptance.Id.Should().NotBeEmpty();
        acceptance.UserId.Should().Be(user.Id);
        acceptance.OfferVersion.Should().Be(LegalDocumentVersions.Offer);
        acceptance.PrivacyPolicyVersion.Should().Be(LegalDocumentVersions.PrivacyPolicy);
        acceptance.AcceptedAt.Should().Be(Now);
        _loginRepository.Verify(
            repository => repository.SaveChangesAsync(It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_NewUserWithoutEmail_SkipsEmailConflictCheck()
    {
        // Arrange
        _userRepository
            .Setup(repository => repository.FindByExternalIdAsync("yandex-id", "YandexID", It.IsAny<CancellationToken>()))
            .ReturnsAsync((User?)null);

        Mock<IOAuthProvider> provider = BuildProvider(
            kind: OAuthProviderKind.Yandex,
            userInfo: new OAuthUserInfo
            {
                ExternalId = "yandex-id",
                Email = string.Empty,
                EmailVerified = true,
            });
        CompleteOAuthCallbackCommandHandler handler = BuildHandler(new[] { provider.Object }, BuildState(provider: "Yandex"));

        // Act
        await handler.Handle(BuildCommand(provider: OAuthProviderKind.Yandex), CancellationToken.None);

        // Assert
        _userRepository.Verify(
            repository => repository.FindByEmailAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
        User user = Assert.Single(_addedUsers);
        user.EmailConfirmed.Should().BeTrue();
        user.EmailConfirmedAt.Should().Be(Now);
        Assert.Single(_addedTickets);
    }

    [Fact]
    public async Task Handle_NewUser_WithUnverifiedGoogleEmail_CreatesUnconfirmedUser()
    {
        // Arrange
        _userRepository
            .Setup(repository => repository.FindByExternalIdAsync("new-sub", "GoogleID", It.IsAny<CancellationToken>()))
            .ReturnsAsync((User?)null);
        _userRepository
            .Setup(repository => repository.FindByEmailAsync("new@googlemail.com", "GoogleID", It.IsAny<CancellationToken>()))
            .ReturnsAsync((User?)null);

        Mock<IOAuthProvider> provider = BuildProvider(
            userInfo: new OAuthUserInfo
            {
                ExternalId = "new-sub",
                Email = "new@googlemail.com",
                EmailVerified = false,
            });
        CompleteOAuthCallbackCommandHandler handler = BuildHandler(new[] { provider.Object }, BuildState());

        // Act
        await handler.Handle(BuildCommand(), CancellationToken.None);

        // Assert
        User user = Assert.Single(_addedUsers);
        user.EmailConfirmed.Should().BeFalse();
        user.EmailConfirmedAt.Should().BeNull();
        Assert.Single(_addedTickets);
    }

    [Fact]
    public async Task Handle_ExistingUnconfirmedUser_WithUnverifiedGoogleEmail_KeepsUnconfirmed()
    {
        // Arrange
        User user = BuildUser();
        _userRepository
            .Setup(repository => repository.FindByExternalIdAsync("google-sub-001", "GoogleID", It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);

        Mock<IOAuthProvider> provider = BuildProvider(
            userInfo: new OAuthUserInfo
            {
                ExternalId = "google-sub-001",
                Email = "ivan@gmail.com",
                EmailVerified = false,
            });
        CompleteOAuthCallbackCommandHandler handler = BuildHandler(new[] { provider.Object }, BuildState());

        // Act
        await handler.Handle(BuildCommand(), CancellationToken.None);

        // Assert
        user.EmailConfirmed.Should().BeFalse();
        user.EmailConfirmedAt.Should().BeNull();
    }

    [Fact]
    public async Task Handle_ExistingConfirmedUser_WithUnverifiedGoogleEmail_KeepsConfirmed()
    {
        // Arrange
        DateTimeOffset confirmedAt = Now.AddDays(-1);
        User user = BuildUser();
        user.EmailConfirmed = true;
        user.EmailConfirmedAt = confirmedAt;
        _userRepository
            .Setup(repository => repository.FindByExternalIdAsync("google-sub-001", "GoogleID", It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);

        Mock<IOAuthProvider> provider = BuildProvider(
            userInfo: new OAuthUserInfo
            {
                ExternalId = "google-sub-001",
                Email = "ivan@gmail.com",
                EmailVerified = false,
            });
        CompleteOAuthCallbackCommandHandler handler = BuildHandler(new[] { provider.Object }, BuildState());

        // Act
        await handler.Handle(BuildCommand(), CancellationToken.None);

        // Assert
        user.EmailConfirmed.Should().BeTrue();
        user.EmailConfirmedAt.Should().Be(confirmedAt);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Handle_MissingExternalId_ThrowsLoginFailedWithoutCreatingUser(string? externalId)
    {
        // Arrange
        Mock<IOAuthProvider> provider = BuildProvider(
            userInfo: new OAuthUserInfo
            {
                ExternalId = externalId!,
                Email = "ivan@gmail.com",
                EmailVerified = true,
            });
        CompleteOAuthCallbackCommandHandler handler = BuildHandler(new[] { provider.Object }, BuildState());

        // Act
        AppException exception = await Assert.ThrowsAsync<AppException>(
            () => handler.Handle(BuildCommand(), CancellationToken.None));

        // Assert
        exception.Code.Should().Be(IdentityErrorCodes.OAuthLoginFailed);
        _addedUsers.Should().BeEmpty();
        _addedTickets.Should().BeEmpty();
        _userRepository.Verify(
            repository => repository.FindByExternalIdAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
        _loginRepository.Verify(
            repository => repository.SaveChangesAsync(It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_ExternalIdTooLong_ThrowsLoginFailedWithoutCreatingUser()
    {
        // Arrange
        Mock<IOAuthProvider> provider = BuildProvider(
            userInfo: new OAuthUserInfo
            {
                ExternalId = new string('a', 501),
                Email = "ivan@gmail.com",
                EmailVerified = true,
            });
        CompleteOAuthCallbackCommandHandler handler = BuildHandler(new[] { provider.Object }, BuildState());

        // Act
        AppException exception = await Assert.ThrowsAsync<AppException>(
            () => handler.Handle(BuildCommand(), CancellationToken.None));

        // Assert
        exception.Code.Should().Be(IdentityErrorCodes.OAuthLoginFailed);
        _addedUsers.Should().BeEmpty();
        _addedTickets.Should().BeEmpty();
        _userRepository.Verify(
            repository => repository.FindByExternalIdAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_EmailTooLong_ThrowsLoginFailedWithoutCreatingUser()
    {
        // Arrange
        Mock<IOAuthProvider> provider = BuildProvider(
            userInfo: new OAuthUserInfo
            {
                ExternalId = "google-sub-001",
                Email = new string('a', 257),
                EmailVerified = true,
            });
        CompleteOAuthCallbackCommandHandler handler = BuildHandler(new[] { provider.Object }, BuildState());

        // Act
        AppException exception = await Assert.ThrowsAsync<AppException>(
            () => handler.Handle(BuildCommand(), CancellationToken.None));

        // Assert
        exception.Code.Should().Be(IdentityErrorCodes.OAuthLoginFailed);
        _addedUsers.Should().BeEmpty();
        _addedTickets.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_NullUserInfo_ThrowsLoginFailedWithoutCreatingUser()
    {
        // Arrange
        Mock<IOAuthProvider> provider = BuildProvider();
        provider
            .Setup(candidate => candidate.AuthorizeAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((OAuthUserInfo)null!);
        CompleteOAuthCallbackCommandHandler handler = BuildHandler(new[] { provider.Object }, BuildState());

        // Act
        AppException exception = await Assert.ThrowsAsync<AppException>(
            () => handler.Handle(BuildCommand(), CancellationToken.None));

        // Assert
        exception.Code.Should().Be(IdentityErrorCodes.OAuthLoginFailed);
        _addedUsers.Should().BeEmpty();
        _addedTickets.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_NewExternalIdWithSameProviderEmail_ThrowsConflictAndIssuesNoTicket()
    {
        // Arrange
        _userRepository
            .Setup(repository => repository.FindByExternalIdAsync("google-sub-001", "GoogleID", It.IsAny<CancellationToken>()))
            .ReturnsAsync((User?)null);
        _userRepository
            .Setup(repository => repository.FindByEmailAsync("ivan@gmail.com", "GoogleID", It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildUser(externalId: "another-sub"));

        Mock<IOAuthProvider> provider = BuildProvider();
        CompleteOAuthCallbackCommandHandler handler = BuildHandler(new[] { provider.Object }, BuildState());

        // Act
        AppException exception = await Assert.ThrowsAsync<AppException>(
            () => handler.Handle(BuildCommand(), CancellationToken.None));

        // Assert
        exception.Code.Should().Be(ErrorCodes.Common.Conflict);
        _addedUsers.Should().BeEmpty();
        _addedTickets.Should().BeEmpty();
        _loginRepository.Verify(
            repository => repository.SaveChangesAsync(It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_ExistingUnconfirmedUser_WhenProviderEmailDiffers_DoesNotConfirmStoredEmail()
    {
        // Arrange
        User user = BuildUser();
        _userRepository
            .Setup(repository => repository.FindByExternalIdAsync("google-sub-001", "GoogleID", It.IsAny<CancellationToken>()))
            .ReturnsAsync(user);

        Mock<IOAuthProvider> provider = BuildProvider(
            userInfo: new OAuthUserInfo
            {
                ExternalId = "google-sub-001",
                Email = "changed@gmail.com",
                EmailVerified = true,
            });
        CompleteOAuthCallbackCommandHandler handler = BuildHandler(new[] { provider.Object }, BuildState());

        // Act
        await handler.Handle(BuildCommand(), CancellationToken.None);

        // Assert
        user.Email.Should().Be("ivan@gmail.com");
        user.EmailConfirmed.Should().BeFalse();
        user.EmailConfirmedAt.Should().BeNull();
        Assert.Single(_addedTickets);
    }

    [Fact]
    public async Task Handle_ExistingInactiveUser_ThrowsAccountDisabledAndIssuesNoTicket()
    {
        // Arrange
        _userRepository
            .Setup(repository => repository.FindByExternalIdAsync("google-sub-001", "GoogleID", It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildUser(isActive: false));

        Mock<IOAuthProvider> provider = BuildProvider();
        CompleteOAuthCallbackCommandHandler handler = BuildHandler(new[] { provider.Object }, BuildState());

        // Act
        AppException exception = await Assert.ThrowsAsync<AppException>(
            () => handler.Handle(BuildCommand(), CancellationToken.None));

        // Assert
        exception.Code.Should().Be(IdentityErrorCodes.AccountDisabled);
        _addedTickets.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_UnknownProvider_ThrowsProviderNotConfigured()
    {
        // Arrange
        CompleteOAuthCallbackCommandHandler handler = BuildHandler(Array.Empty<IOAuthProvider>());

        // Act
        AppException exception = await Assert.ThrowsAsync<AppException>(
            () => handler.Handle(BuildCommand(), CancellationToken.None));

        // Assert
        exception.Code.Should().Be(IdentityErrorCodes.OAuthProviderNotConfigured);
        _loginRepository.Verify(
            repository => repository.ConsumeStateAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_UnconfiguredProvider_ThrowsProviderNotConfigured()
    {
        // Arrange
        Mock<IOAuthProvider> provider = BuildProvider(configured: false);
        CompleteOAuthCallbackCommandHandler handler = BuildHandler(new[] { provider.Object });

        // Act
        AppException exception = await Assert.ThrowsAsync<AppException>(
            () => handler.Handle(BuildCommand(), CancellationToken.None));

        // Assert
        exception.Code.Should().Be(IdentityErrorCodes.OAuthProviderNotConfigured);
    }

    [Theory]
    [InlineData("", RawState, BindingToken)]
    [InlineData(Code, "", BindingToken)]
    [InlineData(Code, RawState, "")]
    public async Task Handle_MissingCodeStateOrBinding_ThrowsStateInvalidWithoutConsuming(string code, string state, string binding)
    {
        // Arrange
        Mock<IOAuthProvider> provider = BuildProvider();
        CompleteOAuthCallbackCommandHandler handler = BuildHandler(new[] { provider.Object }, BuildState());

        // Act
        AppException exception = await Assert.ThrowsAsync<AppException>(
            () => handler.Handle(BuildCommand(code: code, state: state, bindingToken: binding), CancellationToken.None));

        // Assert
        exception.Code.Should().Be(IdentityErrorCodes.OAuthStateInvalid);
        _loginRepository.Verify(
            repository => repository.ConsumeStateAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
        _authorizedCodes.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_StateNotFoundOrExpiredOrConsumed_ThrowsStateInvalidWithoutCallingProvider()
    {
        // Arrange
        Mock<IOAuthProvider> provider = BuildProvider();
        CompleteOAuthCallbackCommandHandler handler = BuildHandler(new[] { provider.Object }, state: null);

        // Act
        AppException exception = await Assert.ThrowsAsync<AppException>(
            () => handler.Handle(BuildCommand(), CancellationToken.None));

        // Assert
        exception.Code.Should().Be(IdentityErrorCodes.OAuthStateInvalid);
        _authorizedCodes.Should().BeEmpty();
        _addedTickets.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_BindingMismatch_ThrowsStateInvalidWithoutCallingProvider()
    {
        // Arrange
        Mock<IOAuthProvider> provider = BuildProvider();
        CompleteOAuthCallbackCommandHandler handler = BuildHandler(new[] { provider.Object }, BuildState());

        // Act
        AppException exception = await Assert.ThrowsAsync<AppException>(
            () => handler.Handle(BuildCommand(bindingToken: "another-browser-binding"), CancellationToken.None));

        // Assert
        exception.Code.Should().Be(IdentityErrorCodes.OAuthStateInvalid);
        _authorizedCodes.Should().BeEmpty();
        _addedTickets.Should().BeEmpty();
        _loginRepository.Verify(
            repository => repository.ConsumeStateAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_ProviderMismatch_ThrowsStateInvalidWithoutCallingProvider()
    {
        // Arrange
        Mock<IOAuthProvider> provider = BuildProvider();
        CompleteOAuthCallbackCommandHandler handler = BuildHandler(new[] { provider.Object }, BuildState(provider: "Yandex"));

        // Act
        AppException exception = await Assert.ThrowsAsync<AppException>(
            () => handler.Handle(BuildCommand(provider: OAuthProviderKind.Google), CancellationToken.None));

        // Assert
        exception.Code.Should().Be(IdentityErrorCodes.OAuthStateInvalid);
        _authorizedCodes.Should().BeEmpty();
        _loginRepository.Verify(
            repository => repository.ConsumeStateAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                "Google",
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_ProviderExchangeFails_ThrowsLoginFailedWithInnerExceptionAndNoTicket()
    {
        // Arrange
        Mock<IOAuthProvider> provider = BuildProvider();
        provider
            .Setup(candidate => candidate.AuthorizeAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("provider unavailable"));

        CompleteOAuthCallbackCommandHandler handler = BuildHandler(new[] { provider.Object }, BuildState());

        // Act
        AppException exception = await Assert.ThrowsAsync<AppException>(
            () => handler.Handle(BuildCommand(), CancellationToken.None));

        // Assert
        exception.Code.Should().Be(IdentityErrorCodes.OAuthLoginFailed);
        exception.InnerException.Should().BeOfType<HttpRequestException>();
        _addedTickets.Should().BeEmpty();
        _addedUsers.Should().BeEmpty();
        _loginRepository.Verify(
            repository => repository.SaveChangesAsync(It.IsAny<CancellationToken>()),
            Times.Never);
    }
}
