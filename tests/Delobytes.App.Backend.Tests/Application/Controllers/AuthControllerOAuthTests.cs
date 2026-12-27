using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Identity.Api.Controllers;
using Delobytes.App.Backend.Identity.Application.Commands;
using Delobytes.App.Backend.Identity.Application.Errors;
using Delobytes.App.Backend.Identity.Application.Models;
using Delobytes.App.Backend.Identity.Application.Options;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using FluentAssertions;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using Moq;

namespace Delobytes.App.Backend.Tests.Application.Controllers;

/// <summary>
/// Tests for the AuthController OAuth authorize, callback and ticket exchange endpoints.
/// </summary>
public class AuthControllerOAuthTests
{
    private const string BindingCookieName = "oauth_binding_test";
    private const string YandexFrontendCallback = "https://app.example.test/auth/yandex/callback";
    private const string GoogleFrontendCallback = "https://app.example.test/auth/google/callback";

    private readonly Mock<IMediator> _mediator = new();
    private readonly Mock<ILogger<AuthController>> _logger = new();
    private readonly Mock<IUserContext> _userContext = new();
    private readonly Mock<ITenantContext> _tenantContext = new();
    private readonly OAuthOptions _options;

    public AuthControllerOAuthTests()
    {
        _options = new OAuthOptions
        {
            SecureCookies = false,
            BindingCookieName = BindingCookieName,
        };
        _options.Yandex.RedirectUri = "https://api.example.test/api/auth/yandex/callback";
        _options.Yandex.FrontendCallbackUrl = YandexFrontendCallback;
        _options.Google.RedirectUri = "https://api.example.test/api/auth/google/callback";
        _options.Google.FrontendCallbackUrl = GoogleFrontendCallback;
    }

    private AuthController BuildController(DefaultHttpContext? httpContext = null)
    {
        AuthController controller = new AuthController(
            _mediator.Object,
            _logger.Object,
            _userContext.Object,
            _tenantContext.Object,
            Microsoft.Extensions.Options.Options.Create(_options),
            Microsoft.Extensions.Options.Options.Create(new SessionOptions()));

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = httpContext ?? new DefaultHttpContext(),
        };

        return controller;
    }

    private static DefaultHttpContext BuildContextWithBindingCookie(string? bindingToken)
    {
        DefaultHttpContext context = new DefaultHttpContext();

        if (bindingToken is not null)
        {
            context.Request.Headers.Cookie = $"{BindingCookieName}={bindingToken}";
        }

        return context;
    }

    private void SetupStart(StartOAuthLoginResponse response)
    {
        _mediator
            .Setup(mediator => mediator.Send(It.IsAny<StartOAuthLoginCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(response);
    }

    private void SetupComplete(CompleteOAuthCallbackResponse response)
    {
        _mediator
            .Setup(mediator => mediator.Send(It.IsAny<CompleteOAuthCallbackCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(response);
    }

    [Theory]
    [InlineData("yandex", OAuthProviderKind.Yandex)]
    [InlineData("google", OAuthProviderKind.Google)]
    public async Task OAuthAuthorize_ConfiguredProvider_RedirectsToProviderAndSetsBindingCookie(
        string providerRoute,
        OAuthProviderKind expectedKind)
    {
        // Arrange
        SetupStart(new StartOAuthLoginResponse
        {
            AuthorizationUrl = "https://provider.example/authorize?state=abc&code_challenge=xyz",
            BindingToken = "binding-token-value",
        });

        DefaultHttpContext context = new DefaultHttpContext();
        AuthController controller = BuildController(context);

        // Act
        IActionResult result = await controller.OAuthAuthorize(providerRoute, CancellationToken.None);

        // Assert
        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Be("https://provider.example/authorize?state=abc&code_challenge=xyz");

        string setCookie = context.Response.Headers.SetCookie.ToString();
        setCookie.Should().Contain($"{BindingCookieName}=binding-token-value");
        setCookie.Should().ContainEquivalentOf("httponly");
        setCookie.Should().ContainEquivalentOf("samesite=lax");
        setCookie.Should().Contain("path=/api/auth");
        setCookie.Should().NotContainEquivalentOf("secure");

        _mediator.Verify(
            mediator => mediator.Send(
                It.Is<StartOAuthLoginCommand>(command => command.Provider == expectedKind),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Theory]
    [InlineData("yandex")]
    [InlineData("google")]
    public async Task OAuthAuthorize_ConfiguredProvider_CoversStateAndTicketLifetimeInBindingCookie(string providerRoute)
    {
        // Arrange
        _options.SecureCookies = true;
        _options.StateTtlMinutes = 12;
        _options.TicketTtlSeconds = 45;
        SetupStart(new StartOAuthLoginResponse
        {
            AuthorizationUrl = "https://provider.example/authorize?state=abc&code_challenge=xyz",
            BindingToken = "binding-token-value",
        });

        DefaultHttpContext context = new DefaultHttpContext();
        AuthController controller = BuildController(context);

        // Act
        await controller.OAuthAuthorize(providerRoute, CancellationToken.None);

        // Assert
        string setCookie = context.Response.Headers.SetCookie.ToString();
        SetCookieHeaderValue cookie = SetCookieHeaderValue.Parse(setCookie);
        cookie.Name.ToString().Should().Be(BindingCookieName);
        cookie.MaxAge.Should().Be(TimeSpan.FromMinutes(12) + TimeSpan.FromSeconds(45));
        cookie.HttpOnly.Should().BeTrue();
        cookie.Secure.Should().BeTrue();
        setCookie.Should().ContainEquivalentOf("samesite=lax");
        setCookie.Should().Contain("path=/api/auth");
    }

    [Fact]
    public async Task OAuthAuthorize_UnknownProvider_ThrowsNotFound()
    {
        // Act
        AppException exception = await Assert.ThrowsAsync<AppException>(
            () => BuildController().OAuthAuthorize("vk", CancellationToken.None));

        // Assert
        exception.Code.Should().Be(ErrorCodes.Common.NotFound);
        _mediator.Verify(
            mediator => mediator.Send(It.IsAny<StartOAuthLoginCommand>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task OAuthCallback_ValidStateAndCookie_RedirectsToFrontendWithTicketAndKeepsBindingCookie()
    {
        // Arrange
        SetupComplete(new CompleteOAuthCallbackResponse { Ticket = "one-time-ticket" });

        DefaultHttpContext context = BuildContextWithBindingCookie("binding-token");
        AuthController controller = BuildController(context);

        // Act
        IActionResult result = await controller.OAuthCallback(
            "google",
            "auth-code-value",
            "state-value",
            null,
            CancellationToken.None);

        // Assert
        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Be($"{GoogleFrontendCallback}?ticket=one-time-ticket");

        // The ticket is bound to this cookie and is exchanged only by the same browser.
        context.Response.Headers.SetCookie.ToString().Should().BeEmpty();

        _mediator.Verify(
            mediator => mediator.Send(
                It.Is<CompleteOAuthCallbackCommand>(command =>
                    command.Provider == OAuthProviderKind.Google &&
                    command.Code == "auth-code-value" &&
                    command.State == "state-value" &&
                    command.BindingToken == "binding-token"),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Theory]
    [InlineData("access_denied", "oauth_denied")]
    [InlineData("server_error", "oauth_failed")]
    public async Task OAuthCallback_ProviderError_RedirectsWithMappedErrorAndSkipsExchange(
        string providerError,
        string expectedError)
    {
        // Arrange
        DefaultHttpContext context = BuildContextWithBindingCookie("binding-token");
        AuthController controller = BuildController(context);

        // Act
        IActionResult result = await controller.OAuthCallback(
            "yandex",
            null,
            null,
            providerError,
            CancellationToken.None);

        // Assert
        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Be($"{YandexFrontendCallback}?error={expectedError}");
        context.Response.Headers.SetCookie.ToString().Should().Contain($"{BindingCookieName}=");
        _mediator.Verify(
            mediator => mediator.Send(It.IsAny<CompleteOAuthCallbackCommand>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Theory]
    [InlineData(null, "state-value", "binding-token")]
    [InlineData("auth-code", null, "binding-token")]
    [InlineData("auth-code", "state-value", null)]
    public async Task OAuthCallback_MissingCodeStateOrCookie_RedirectsWithStateError(
        string? code,
        string? state,
        string? bindingToken)
    {
        // Arrange
        DefaultHttpContext context = BuildContextWithBindingCookie(bindingToken);
        AuthController controller = BuildController(context);

        // Act
        IActionResult result = await controller.OAuthCallback(
            "google",
            code,
            state,
            null,
            CancellationToken.None);

        // Assert
        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Be($"{GoogleFrontendCallback}?error=oauth_state_invalid");
        _mediator.Verify(
            mediator => mediator.Send(It.IsAny<CompleteOAuthCallbackCommand>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Theory]
    [InlineData("state")]
    [InlineData("provider")]
    [InlineData("failed")]
    public async Task OAuthCallback_MediatorAppException_RedirectsWithMappedError(string failureKind)
    {
        // Arrange
        ErrorCode code = failureKind switch
        {
            "state" => IdentityErrorCodes.OAuthStateInvalid,
            "provider" => IdentityErrorCodes.OAuthProviderNotConfigured,
            _ => IdentityErrorCodes.OAuthLoginFailed,
        };

        string expectedError = failureKind switch
        {
            "state" => "oauth_state_invalid",
            "provider" => "oauth_provider_unavailable",
            _ => "oauth_failed",
        };

        _mediator
            .Setup(mediator => mediator.Send(It.IsAny<CompleteOAuthCallbackCommand>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AppException(code));

        DefaultHttpContext context = BuildContextWithBindingCookie("binding-token");
        AuthController controller = BuildController(context);

        // Act
        IActionResult result = await controller.OAuthCallback(
            "google",
            "auth-code",
            "state-value",
            null,
            CancellationToken.None);

        // Assert
        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Be($"{GoogleFrontendCallback}?error={expectedError}");
    }

    [Fact]
    public async Task OAuthCallback_UnexpectedException_RedirectsWithGenericError()
    {
        // Arrange
        _mediator
            .Setup(mediator => mediator.Send(It.IsAny<CompleteOAuthCallbackCommand>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("boom"));

        DefaultHttpContext context = BuildContextWithBindingCookie("binding-token");
        AuthController controller = BuildController(context);

        // Act
        IActionResult result = await controller.OAuthCallback(
            "google",
            "auth-code",
            "state-value",
            null,
            CancellationToken.None);

        // Assert
        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Be($"{GoogleFrontendCallback}?error=oauth_failed");
    }

    [Fact]
    public async Task OAuthCallback_ProviderNotConfiguredWithoutFrontendUrl_ThrowsProviderNotConfigured()
    {
        // Arrange
        _options.Google.FrontendCallbackUrl = string.Empty;
        AuthController controller = BuildController(BuildContextWithBindingCookie("binding-token"));

        // Act
        AppException exception = await Assert.ThrowsAsync<AppException>(
            () => controller.OAuthCallback("google", "auth-code", "state-value", null, CancellationToken.None));

        // Assert
        exception.Code.Should().Be(IdentityErrorCodes.OAuthProviderNotConfigured);
    }

    [Fact]
    public async Task OAuthCallback_UnknownProvider_ThrowsNotFound()
    {
        // Act
        AppException exception = await Assert.ThrowsAsync<AppException>(
            () => BuildController().OAuthCallback("vk", "code", "state", null, CancellationToken.None));

        // Assert
        exception.Code.Should().Be(ErrorCodes.Common.NotFound);
    }

    [Fact]
    public async Task ExchangeOAuthTicket_MapsTicketAndBindingCookieToCommandAndDeletesCookie()
    {
        // Arrange
        LoginResponse expected = new LoginResponse
        {
            AccessToken = "jwt-token",
            UserId = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            RequiresTenantSetup = false,
        };

        _mediator
            .Setup(mediator => mediator.Send(It.IsAny<ExchangeOAuthLoginTicketCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(expected);

        DefaultHttpContext context = BuildContextWithBindingCookie("binding-token");
        AuthController controller = BuildController(context);

        // Act
        ActionResult<LoginResponse> result = await controller.ExchangeOAuthTicket(
            new OAuthExchangeRequest { Ticket = "ticket-value" },
            CancellationToken.None);

        // Assert
        OkObjectResult okResult = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeSameAs(expected);
        context.Response.Headers.SetCookie.ToString().Should().Contain($"{BindingCookieName}=");
        _mediator.Verify(
            mediator => mediator.Send(
                It.Is<ExchangeOAuthLoginTicketCommand>(command =>
                    command.Ticket == "ticket-value" &&
                    command.BindingToken == "binding-token"),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ExchangeOAuthTicket_MissingBindingCookie_PassesEmptyBindingToken()
    {
        // Arrange
        LoginResponse expected = new LoginResponse { AccessToken = "jwt-token", UserId = Guid.NewGuid() };

        _mediator
            .Setup(mediator => mediator.Send(It.IsAny<ExchangeOAuthLoginTicketCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(expected);

        AuthController controller = BuildController();

        // Act
        await controller.ExchangeOAuthTicket(
            new OAuthExchangeRequest { Ticket = "ticket-value" },
            CancellationToken.None);

        // Assert
        _mediator.Verify(
            mediator => mediator.Send(
                It.Is<ExchangeOAuthLoginTicketCommand>(command =>
                    command.Ticket == "ticket-value" &&
                    command.BindingToken == string.Empty),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }
}
