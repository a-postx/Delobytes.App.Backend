using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Identity.Application.Commands;
using Delobytes.App.Backend.Identity.Application.Errors;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Application.Models;
using Delobytes.App.Backend.Identity.Application.Options;
using Delobytes.App.Backend.Identity.Application.Services;
using Delobytes.App.Backend.Identity.Domain.Entities;
using Delobytes.Testing;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Moq;

namespace Delobytes.App.Backend.Tests.Application.Identity.Commands;

/// <summary>
/// Tests for StartOAuthLoginCommandHandler.
/// </summary>
public class StartOAuthLoginCommandHandlerTests
{
    private const string RedirectUri = "https://api.example.test/api/auth/google/callback";
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 26, 10, 0, 0, TimeSpan.Zero);

    private readonly Mock<IOAuthLoginRepository> _loginRepository = new();
    private readonly List<OAuthAuthorizationState> _addedStates = new();
    private readonly List<string> _capturedStates = new();
    private readonly List<string> _capturedChallenges = new();

    private static StartOAuthLoginCommand BuildCommand(OAuthProviderKind provider)
    {
        return new StartOAuthLoginCommand
        {
            Provider = provider,
        };
    }

    public StartOAuthLoginCommandHandlerTests()
    {
        _loginRepository
            .Setup(repository => repository.AddState(It.IsAny<OAuthAuthorizationState>()))
            .Callback<OAuthAuthorizationState>(state => _addedStates.Add(state));
        _loginRepository
            .Setup(repository => repository.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);
    }

    private Mock<IOAuthProvider> BuildProvider(
        OAuthProviderKind kind = OAuthProviderKind.Google,
        bool configured = true)
    {
        Mock<IOAuthProvider> provider = new();
        provider.SetupGet(candidate => candidate.Kind).Returns(kind);
        provider.SetupGet(candidate => candidate.IsConfigured).Returns(configured);
        provider.SetupGet(candidate => candidate.RedirectUri).Returns(RedirectUri);
        provider
            .Setup(candidate => candidate.BuildAuthorizationUrl(It.IsAny<string>(), It.IsAny<string>()))
            .Returns<string, string>((state, codeChallenge) =>
            {
                _capturedStates.Add(state);
                _capturedChallenges.Add(codeChallenge);
                return $"https://provider.example/authorize?state={Uri.EscapeDataString(state)}&code_challenge={Uri.EscapeDataString(codeChallenge)}";
            });
        return provider;
    }

    private StartOAuthLoginCommandHandler BuildHandler(params IOAuthProvider[] providers)
    {
        return new StartOAuthLoginCommandHandler(
            providers,
            _loginRepository.Object,
            Microsoft.Extensions.Options.Options.Create(new OAuthOptions()),
            new FixedTimeProvider(Now));
    }

    [Fact]
    public async Task Handle_ConfiguredProvider_PersistsHashedStatePkceAndBrowserBinding()
    {
        // Arrange
        Mock<IOAuthProvider> provider = BuildProvider();
        StartOAuthLoginCommandHandler handler = BuildHandler(provider.Object);

        // Act
        StartOAuthLoginResponse response = await handler.Handle(
            BuildCommand(OAuthProviderKind.Google),
            CancellationToken.None);

        // Assert
        OAuthAuthorizationState state = Assert.Single(_addedStates);
        string rawState = Assert.Single(_capturedStates);
        string codeChallenge = Assert.Single(_capturedChallenges);

        response.AuthorizationUrl.Should().Be(
            $"https://provider.example/authorize?state={Uri.EscapeDataString(rawState)}&code_challenge={Uri.EscapeDataString(codeChallenge)}");
        response.BindingToken.Should().NotBeNullOrWhiteSpace();
        response.BindingToken.Should().NotBe(rawState);

        state.Id.Should().NotBeEmpty();
        state.StateHash.Should().Be(OAuthPkce.Hash(rawState));
        state.StateHash.Should().NotBe(rawState);
        state.Provider.Should().Be("Google");
        state.RedirectUri.Should().Be(RedirectUri);
        state.BindingHash.Should().Be(OAuthPkce.Hash(response.BindingToken));
        state.BindingHash.Should().NotBe(response.BindingToken);
        state.CodeVerifier.Should().NotBeNullOrWhiteSpace();
        state.CodeVerifier.Should().NotBe(codeChallenge);
        OAuthPkce.CreateCodeChallenge(state.CodeVerifier).Should().Be(codeChallenge);
        state.CreatedAt.Should().Be(Now);
        state.ExpiresAt.Should().Be(Now.AddMinutes(10));
        state.ConsumedAt.Should().BeNull();

        _loginRepository.Verify(
            repository => repository.SaveChangesAsync(It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_TwoStarts_ProduceDifferentStateVerifierAndBinding()
    {
        // Arrange
        Mock<IOAuthProvider> provider = BuildProvider();
        StartOAuthLoginCommandHandler handler = BuildHandler(provider.Object);

        // Act
        StartOAuthLoginResponse first = await handler.Handle(
            BuildCommand(OAuthProviderKind.Google),
            CancellationToken.None);
        StartOAuthLoginResponse second = await handler.Handle(
            BuildCommand(OAuthProviderKind.Google),
            CancellationToken.None);

        // Assert
        _addedStates.Should().HaveCount(2);
        _capturedStates[0].Should().NotBe(_capturedStates[1]);
        _addedStates[0].CodeVerifier.Should().NotBe(_addedStates[1].CodeVerifier);
        _addedStates[0].BindingHash.Should().NotBe(_addedStates[1].BindingHash);
        first.BindingToken.Should().NotBe(second.BindingToken);
    }

    [Fact]
    public async Task Handle_UnknownProvider_ThrowsProviderNotConfigured()
    {
        // Arrange
        StartOAuthLoginCommandHandler handler = BuildHandler();

        // Act
        AppException exception = await Assert.ThrowsAsync<AppException>(
            () => handler.Handle(
                BuildCommand(OAuthProviderKind.Yandex),
                CancellationToken.None));

        // Assert
        exception.Code.Should().Be(IdentityErrorCodes.OAuthProviderNotConfigured);
        _addedStates.Should().BeEmpty();
        _loginRepository.Verify(
            repository => repository.SaveChangesAsync(It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_UnconfiguredProvider_ThrowsProviderNotConfiguredAndPersistsNothing()
    {
        // Arrange
        Mock<IOAuthProvider> provider = BuildProvider(configured: false);
        StartOAuthLoginCommandHandler handler = BuildHandler(provider.Object);

        // Act
        AppException exception = await Assert.ThrowsAsync<AppException>(
            () => handler.Handle(
                BuildCommand(OAuthProviderKind.Google),
                CancellationToken.None));

        // Assert
        exception.Code.Should().Be(IdentityErrorCodes.OAuthProviderNotConfigured);
        _addedStates.Should().BeEmpty();
        _capturedStates.Should().BeEmpty();
        provider.Verify(
            candidate => candidate.BuildAuthorizationUrl(It.IsAny<string>(), It.IsAny<string>()),
            Times.Never);
    }
}
