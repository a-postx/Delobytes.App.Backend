using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Identity.Api.Controllers;
using Delobytes.App.Backend.Identity.Application.Commands;
using Delobytes.App.Backend.Identity.Application.Options;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using FluentAssertions;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Moq;

namespace Delobytes.App.Backend.Tests.Application.Controllers;

/// <summary>
/// Controller-level coverage of the email confirmation and password reset endpoints:
/// status codes, body shapes and command mapping.
/// </summary>
public class AuthEmailFlowTests
{
    private readonly Mock<IMediator> _mediator = new();
    private readonly Mock<ILogger<AuthController>> _logger = new();
    private readonly Mock<IUserContext> _userContext = new();
    private readonly Mock<ITenantContext> _tenantContext = new();

    private AuthController BuildController()
        => new AuthController(
            _mediator.Object,
            _logger.Object,
            _userContext.Object,
            _tenantContext.Object,
            Microsoft.Extensions.Options.Options.Create(new OAuthOptions()),
            Microsoft.Extensions.Options.Options.Create(new SessionOptions()));

    [Fact]
    public async Task Register_NewAccount_Returns202WithoutToken()
    {
        // Arrange
        RegisterResponse expected = new RegisterResponse
        {
            Success = true,
            EmailConfirmationRequired = true,
        };

        _mediator
            .Setup(m => m.Send(It.IsAny<RegisterCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(expected);

        // Act
        ActionResult<RegisterResponse> result = await BuildController().Register(
            new RegisterCommand { Email = "new@example.com", Password = "Secret123!" },
            CancellationToken.None);

        // Assert
        AcceptedResult accepted = result.Result.Should().BeOfType<AcceptedResult>().Subject;
        accepted.StatusCode.Should().Be(202);
        accepted.Value.Should().BeSameAs(expected);
    }

    [Fact]
    public async Task Register_ExistingUnconfirmedAccount_Returns202WithoutToken()
    {
        // Arrange
        RegisterResponse expected = new RegisterResponse
        {
            UserId = null,
            AccessToken = null,
            Success = true,
            RequiresTenantSetup = false,
            EmailConfirmationRequired = true,
        };

        _mediator
            .Setup(m => m.Send(It.IsAny<RegisterCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(expected);

        // Act
        ActionResult<RegisterResponse> result = await BuildController().Register(
            new RegisterCommand { Email = "pending@example.com", Password = "Secret123!" },
            CancellationToken.None);

        // Assert
        AcceptedResult accepted = result.Result.Should().BeOfType<AcceptedResult>().Subject;
        accepted.StatusCode.Should().Be(202);
        accepted.Value.Should().BeSameAs(expected);
    }

    [Fact]
    public async Task ConfirmEmail_SendsTokenCommandAndReturns204()
    {
        // Act
        IActionResult result = await BuildController().ConfirmEmail(
            new ConfirmEmailRequest { Token = "raw-token" },
            CancellationToken.None);

        // Assert
        _mediator.Verify(m => m.Send(
            It.Is<ConfirmEmailCommand>(c => c.Token == "raw-token"),
            It.IsAny<CancellationToken>()), Times.Once);
        result.Should().BeOfType<NoContentResult>();
    }

    [Fact]
    public async Task ResendEmailConfirmation_AlwaysReturns202()
    {
        // Act
        IActionResult result = await BuildController().ResendEmailConfirmation(
            new ResendEmailConfirmationRequest { Email = "user@example.com" },
            CancellationToken.None);

        // Assert
        _mediator.Verify(m => m.Send(
            It.Is<ResendEmailConfirmationCommand>(c => c.Email == "user@example.com"),
            It.IsAny<CancellationToken>()), Times.Once);
        result.Should().BeOfType<AcceptedResult>();
    }

    [Fact]
    public async Task ForgotPassword_AlwaysReturns202()
    {
        // Act
        IActionResult result = await BuildController().ForgotPassword(
            new ForgotPasswordRequest { Email = "missing@example.com" },
            CancellationToken.None);

        // Assert
        _mediator.Verify(m => m.Send(
            It.Is<ForgotPasswordCommand>(c => c.Email == "missing@example.com"),
            It.IsAny<CancellationToken>()), Times.Once);
        result.Should().BeOfType<AcceptedResult>();
    }

    [Fact]
    public async Task ResetPassword_SendsTokenAndPasswordAndReturns204()
    {
        // Act
        IActionResult result = await BuildController().ResetPassword(
            new ResetPasswordRequest { Token = "raw-token", NewPassword = "NewPassword123!" },
            CancellationToken.None);

        // Assert
        _mediator.Verify(m => m.Send(
            It.Is<ResetPasswordCommand>(c =>
                c.Token == "raw-token" && c.NewPassword == "NewPassword123!"),
            It.IsAny<CancellationToken>()), Times.Once);
        result.Should().BeOfType<NoContentResult>();
    }
}
