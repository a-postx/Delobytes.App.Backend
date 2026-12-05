using System.Threading.Tasks;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Identity.Application.Commands;
using Delobytes.App.Backend.Identity.Application.Models;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Logging;

namespace Delobytes.App.Backend.Identity.Api.Controllers;

/// <summary>
/// Authentication and authorization endpoints.
/// </summary>
[ApiController]
[Route("api/[controller]")]
public class AuthController : TenantApiControllerBase
{
    private readonly IMediator _mediator;
    private readonly ILogger<AuthController> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="AuthController"/> class.
    /// </summary>
    /// <param name="mediator">Mediator instance.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="userContext">Current user context.</param>
    /// <param name="tenantContext">Current tenant context.</param>
    public AuthController(
        IMediator mediator,
        ILogger<AuthController> logger,
        IUserContext userContext,
        ITenantContext tenantContext)
        : base(userContext, tenantContext)
    {
        _mediator = mediator;
        _logger = logger;
    }

    /// <summary>
    /// Register a new user with email/password.
    /// Returns 201 with a session for a new account and 202 without a token for an existing
    /// unconfirmed account, which only receives a fresh confirmation email.
    /// </summary>
    /// <param name="command">Registration details.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Registration result.</returns>
    [HttpPost("register")]
    [AllowAnonymous]
    [EnableRateLimiting("register")]
    public async Task<ActionResult<RegisterResponse>> Register(
        [FromBody] RegisterCommand command,
        CancellationToken cancellationToken)
    {
        RegisterResponse response = await _mediator.Send(command, cancellationToken);

        if (response.AccessToken is null)
        {
            return Accepted(response);
        }

        return StatusCode(StatusCodes.Status201Created, response);
    }

    /// <summary>
    /// Confirms the email address with the token from the email link.
    /// </summary>
    /// <param name="request">Confirmation token.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>No content on success.</returns>
    [HttpPost("confirm-email")]
    [AllowAnonymous]
    [EnableRateLimiting("confirm-email")]
    public async Task<IActionResult> ConfirmEmail(
        [FromBody] ConfirmEmailRequest request,
        CancellationToken cancellationToken)
    {
        await _mediator.Send(
            new ConfirmEmailCommand { Token = request.Token },
            cancellationToken);

        return NoContent();
    }

    /// <summary>
    /// Re-sends the confirmation email. Always answers 202: the outcome must not reveal whether
    /// the address has an account.
    /// </summary>
    /// <param name="request">Email address.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Accepted with an empty body.</returns>
    [HttpPost("confirm-email/resend")]
    [AllowAnonymous]
    [EnableRateLimiting("resend-confirmation")]
    public async Task<IActionResult> ResendEmailConfirmation(
        [FromBody] ResendEmailConfirmationRequest request,
        CancellationToken cancellationToken)
    {
        await _mediator.Send(
            new ResendEmailConfirmationCommand { Email = request.Email },
            cancellationToken);

        return Accepted();
    }

    /// <summary>
    /// Starts a password reset. Always answers 202 for the same neutrality reason.
    /// </summary>
    /// <param name="request">Email address.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Accepted with an empty body.</returns>
    [HttpPost("forgot-password")]
    [AllowAnonymous]
    [EnableRateLimiting("forgot-password")]
    public async Task<IActionResult> ForgotPassword(
        [FromBody] ForgotPasswordRequest request,
        CancellationToken cancellationToken)
    {
        await _mediator.Send(
            new ForgotPasswordCommand { Email = request.Email },
            cancellationToken);

        return Accepted();
    }

    /// <summary>
    /// Sets a new password with the reset token and revokes every existing session.
    /// </summary>
    /// <param name="request">Reset token and the new password.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>No content on success.</returns>
    [HttpPost("reset-password")]
    [AllowAnonymous]
    [EnableRateLimiting("reset-password")]
    public async Task<IActionResult> ResetPassword(
        [FromBody] ResetPasswordRequest request,
        CancellationToken cancellationToken)
    {
        await _mediator.Send(
            new ResetPasswordCommand
            {
                Token = request.Token,
                NewPassword = request.NewPassword,
            },
            cancellationToken);

        return NoContent();
    }

    /// <summary>
    /// Login with email/password. External identities use the OAuth callback endpoints.
    /// </summary>
    /// <param name="request">Login details.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Login result with JWT token.</returns>
    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting("login")]
    public async Task<ActionResult<LoginResponse>> Login(
        [FromBody] LoginRequest request,
        CancellationToken cancellationToken)
    {
        LoginResponse response = await _mediator.Send(
            new LoginCommand
            {
                Email = request.Email,
                Password = request.Password,
            },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Change the password of the current local user and revoke existing tokens.
    /// </summary>
    /// <param name="request">Current and new password.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>No content on success.</returns>
    [HttpPost("change-password")]
    [Authorize]
    public async Task<IActionResult> ChangePassword(
        [FromBody] ChangePasswordRequest request,
        CancellationToken cancellationToken)
    {
        Guid userId = CurrentUserId;

        await _mediator.Send(
            new ChangePasswordCommand
            {
                UserId = userId,
                CurrentPassword = request.CurrentPassword,
                NewPassword = request.NewPassword,
            },
            cancellationToken);

        return NoContent();
    }

    /// <summary>
    /// Create a new tenant for the current user.
    /// </summary>
    /// <param name="request">Tenant creation details.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Tenant creation result with JWT token.</returns>
    [HttpPost("create-tenant")]
    [Authorize]
    public async Task<ActionResult<CreateTenantResponse>> CreateTenant(
        [FromBody] CreateTenantRequest request,
        CancellationToken cancellationToken)
    {
        Guid userId = CurrentUserId;

        Guid? currentTenantId = CurrentTenantIdOrNull;

        CreateTenantResponse response = await _mediator.Send(
            new CreateTenantCommand
            {
                UserId = userId,
                TenantName = request.TenantName,
                CurrentTenantId = currentTenantId,
            },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Complete the Yandex ID OAuth 2.0 authorization-code flow.
    /// The client sends the code received from Yandex; the backend exchanges it
    /// for a Yandex token, resolves or creates the local user account, and returns a local JWT.
    /// </summary>
    /// <param name="request">Authorization code and redirect URI.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Login result with JWT token.</returns>
    [HttpPost("yandex/callback")]
    [AllowAnonymous]
    [EnableRateLimiting("oauth-callback")]
    public async Task<ActionResult<LoginResponse>> YandexCallback(
        [FromBody] OAuthCallbackRequest request,
        CancellationToken cancellationToken)
    {
        LoginResponse response = await SendCallbackAsync(
            OAuthProviderKind.Yandex, request, cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Complete the Google OAuth 2.0 authorization-code flow.
    /// The client sends the code received from Google; the backend exchanges it for a Google token,
    /// resolves or creates the local user account, and returns a local JWT.
    /// </summary>
    /// <param name="request">Authorization code and redirect URI.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Login result with JWT token.</returns>
    [HttpPost("google/callback")]
    [AllowAnonymous]
    [EnableRateLimiting("oauth-callback")]
    public async Task<ActionResult<LoginResponse>> GoogleCallback(
        [FromBody] OAuthCallbackRequest request,
        CancellationToken cancellationToken)
    {
        LoginResponse response = await SendCallbackAsync(
            OAuthProviderKind.Google, request, cancellationToken);

        return Ok(response);
    }

    private async Task<LoginResponse> SendCallbackAsync(
        OAuthProviderKind provider,
        OAuthCallbackRequest request,
        CancellationToken cancellationToken)
    {
        return await _mediator.Send(
            new OAuthCallbackCommand
            {
                Provider = provider,
                Code = request.Code,
                RedirectUri = request.RedirectUri,
            },
            cancellationToken);
    }
}

/// <summary>
/// Request model for OAuth 2.0 callbacks. The provider comes from the route, not the body.
/// </summary>
public class OAuthCallbackRequest
{
    /// <summary>
    /// Gets or sets the authorization code received from the provider.
    /// </summary>
    public string Code { get; set; } = default!;

    /// <summary>
    /// Gets or sets the redirect URI used in the original authorization request.
    /// </summary>
    public string RedirectUri { get; set; } = default!;
}

/// <summary>
/// Request model for local email/password login.
/// </summary>
public class LoginRequest
{
    /// <summary>
    /// Gets or sets the email address.
    /// </summary>
    public string Email { get; set; } = default!;

    /// <summary>
    /// Gets or sets the password.
    /// </summary>
    public string Password { get; set; } = default!;
}

/// <summary>
/// Request model for changing the current user's password.
/// </summary>
public class ChangePasswordRequest
{
    /// <summary>
    /// Gets or sets the current password.
    /// </summary>
    public string CurrentPassword { get; set; } = default!;

    /// <summary>
    /// Gets or sets the new password.
    /// </summary>
    public string NewPassword { get; set; } = default!;
}

/// <summary>
/// Request model for confirming the email address.
/// </summary>
public class ConfirmEmailRequest
{
    /// <summary>
    /// Gets or sets the raw token from the email link.
    /// </summary>
    public string Token { get; set; } = default!;
}

/// <summary>
/// Request model for re-sending the confirmation email.
/// </summary>
public class ResendEmailConfirmationRequest
{
    /// <summary>
    /// Gets or sets the email address.
    /// </summary>
    public string Email { get; set; } = default!;
}

/// <summary>
/// Request model for starting a password reset.
/// </summary>
public class ForgotPasswordRequest
{
    /// <summary>
    /// Gets or sets the email address.
    /// </summary>
    public string Email { get; set; } = default!;
}

/// <summary>
/// Request model for setting a new password with a reset token.
/// </summary>
public class ResetPasswordRequest
{
    /// <summary>
    /// Gets or sets the raw token from the reset link.
    /// </summary>
    public string Token { get; set; } = default!;

    /// <summary>
    /// Gets or sets the new password.
    /// </summary>
    public string NewPassword { get; set; } = default!;
}

/// <summary>
/// Request model for creating a tenant.
/// </summary>
public class CreateTenantRequest
{
    /// <summary>
    /// Gets or sets the tenant name.
    /// </summary>
    public string TenantName { get; set; } = default!;
}
