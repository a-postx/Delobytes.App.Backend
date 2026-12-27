using System.Text.Json;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Identity.Api.Controllers;
using Delobytes.App.Backend.Identity.Application.Commands;
using Delobytes.App.Backend.Identity.Application.Options;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using FluentAssertions;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;
using Moq;

namespace Delobytes.App.Backend.Tests.Application.Controllers;

/// <summary>
/// Tests for the local email/password login endpoint.
/// </summary>
public class AuthControllerLoginTests
{
    private readonly Mock<IMediator> _mediator = new();
    private readonly Mock<ILogger<AuthController>> _logger = new();
    private readonly Mock<IUserContext> _userContext = new();
    private readonly Mock<ITenantContext> _tenantContext = new();

    private AuthController BuildController(SessionOptions? sessionOptions = null)
    {
        AuthController controller = new AuthController(
            _mediator.Object,
            _logger.Object,
            _userContext.Object,
            _tenantContext.Object,
            Microsoft.Extensions.Options.Options.Create(new OAuthOptions()),
            Microsoft.Extensions.Options.Options.Create(sessionOptions ?? new SessionOptions()));

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext(),
        };

        return controller;
    }

    [Fact]
    public async Task Login_MapsRequestToPasswordLoginCommand()
    {
        // Arrange
        LoginResponse expected = new LoginResponse
        {
            AccessToken = "jwt",
            UserId = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            RequiresTenantSetup = false,
        };

        _mediator
            .Setup(m => m.Send(It.IsAny<LoginCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(expected);

        LoginRequest request = new LoginRequest
        {
            Email = "user@example.com",
            Password = "secret",
        };

        // Act
        ActionResult<LoginResponse> result = await BuildController()
            .Login(request, CancellationToken.None);

        // Assert
        _mediator.Verify(
            m => m.Send(
                It.Is<LoginCommand>(c => c.Email == "user@example.com" && c.Password == "secret"),
                It.IsAny<CancellationToken>()),
            Times.Once);

        OkObjectResult okResult = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeSameAs(expected);
    }

    [Fact]
    public async Task Login_ProductionConfiguration_UsesSecureHttpOnlyRefreshCookie()
    {
        // Arrange
        IConfiguration configuration = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json")
            .AddJsonFile("appsettings.Production.json")
            .Build();
        SessionOptions sessionOptions = configuration.GetSection("Sessions").Get<SessionOptions>() ?? new SessionOptions();
        sessionOptions.SecureCookies.Should().BeTrue();

        LoginResponse expected = new LoginResponse
        {
            AccessToken = "jwt",
            UserId = Guid.NewGuid(),
            RefreshToken = "raw-refresh-token",
            RefreshTokenExpiresAt = DateTimeOffset.UtcNow.AddDays(30),
        };
        _mediator
            .Setup(m => m.Send(It.IsAny<LoginCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(expected);
        AuthController controller = BuildController(sessionOptions);

        // Act
        ActionResult<LoginResponse> result = await controller.Login(
            new LoginRequest { Email = "user@example.com", Password = "secret" },
            CancellationToken.None);

        // Assert
        result.Result.Should().BeOfType<OkObjectResult>();
        string setCookie = controller.HttpContext.Response.Headers.SetCookie.ToString();
        SetCookieHeaderValue cookie = SetCookieHeaderValue.Parse(setCookie);
        cookie.Name.ToString().Should().Be(sessionOptions.RefreshCookieName);
        cookie.HttpOnly.Should().BeTrue();
        cookie.Secure.Should().BeTrue();
    }

    [Fact]
    public void LoginRequest_DeserializationWithExternalIdentityFields_KeepsOnlyEmailAndPassword()
    {
        // Arrange
        const string json = """
            {
              "email": "user@example.com",
              "password": "secret",
              "identityProvider": "YandexID",
              "externalId": "123456789"
            }
            """;

        // Act
        LoginRequest? request = JsonSerializer.Deserialize<LoginRequest>(
            json,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));

        // Assert
        request.Should().NotBeNull();
        request!.Email.Should().Be("user@example.com");
        request.Password.Should().Be("secret");
    }

    [Fact]
    public async Task ChangePassword_AuthenticatedUser_SendsCommandWithUserIdFromContext()
    {
        // Arrange
        Guid userId = Guid.NewGuid();
        _userContext.SetupGet(c => c.UserId).Returns(userId);
        AuthController controller = BuildController();

        ChangePasswordRequest request = new ChangePasswordRequest
        {
            CurrentPassword = "old-password",
            NewPassword = "new-password",
        };

        // Act
        IActionResult result = await controller.ChangePassword(request, CancellationToken.None);

        // Assert
        _mediator.Verify(
            m => m.Send(
                It.Is<ChangePasswordCommand>(c =>
                    c.UserId == userId
                    && c.CurrentPassword == "old-password"
                    && c.NewPassword == "new-password"),
                It.IsAny<CancellationToken>()),
            Times.Once);

        result.Should().BeOfType<NoContentResult>();
    }

    [Fact]
    public async Task ChangePassword_WithoutUser_ThrowsUnauthorized()
    {
        // Arrange
        _userContext.SetupGet(c => c.UserId).Returns((Guid?)null);
        AuthController controller = BuildController();

        // Act
        Func<Task> act = () => controller.ChangePassword(
            new ChangePasswordRequest { CurrentPassword = "old", NewPassword = "new" },
            CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<UnauthorizedAccessException>();
        _mediator.Verify(
            m => m.Send(It.IsAny<ChangePasswordCommand>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }
}
