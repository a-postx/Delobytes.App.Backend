using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Contracts.Security;
using Delobytes.App.Backend.Identity.Application.Commands;
using Delobytes.App.Backend.Identity.Application.Errors;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Application.Models;
using Delobytes.App.Backend.Identity.Application.Options;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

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
    private readonly IOptions<OAuthOptions> _oauthOptions;
    private readonly IOptions<SessionOptions> _sessionOptions;

    /// <param name="mediator">Mediator instance.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="userContext">Current user context.</param>
    /// <param name="tenantContext">Current tenant context.</param>
    /// <param name="oauthOptions">OAuth flow settings.</param>
    /// <param name="sessionOptions">Refresh-session settings.</param>
    public AuthController(
        IMediator mediator,
        ILogger<AuthController> logger,
        IUserContext userContext,
        ITenantContext tenantContext,
        IOptions<OAuthOptions> oauthOptions,
        IOptions<SessionOptions> sessionOptions)
        : base(userContext, tenantContext)
    {
        _mediator = mediator;
        _logger = logger;
        _oauthOptions = oauthOptions;
        _sessionOptions = sessionOptions;
    }

    /// <summary>
    /// Register a new user with email/password. Always answers 202 with the same body, so the
    /// response does not reveal whether the address already has an account. No session is issued;
    /// the user signs in after confirming the address.
    /// </summary>
    /// <param name="command">Registration details.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Accepted registration result.</returns>
    [HttpPost("register")]
    [AllowAnonymous]
    [EnableRateLimiting("register")]
    [EnableCors(CorsPolicies.OAuthFrontend)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<RegisterResponse>> Register(
        [FromBody] RegisterCommand command,
        CancellationToken cancellationToken)
    {
        RegisterResponse response = await _mediator.Send(command, cancellationToken);

        return Accepted(response);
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
    [EnableCors(CorsPolicies.OAuthFrontend)]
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
    [EnableCors(CorsPolicies.OAuthFrontend)]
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
    [EnableCors(CorsPolicies.OAuthFrontend)]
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
    [EnableCors(CorsPolicies.OAuthFrontend)]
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
    [EnableCors(CorsPolicies.OAuthFrontend)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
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

        SetRefreshCookieIfPresent(response.RefreshToken, response.RefreshTokenExpiresAt);

        return Ok(response);
    }

    /// <summary>
    /// Rotates the refresh token held in the HttpOnly cookie and returns a new short-lived access token.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>New login response; the rotated refresh token is set as a cookie.</returns>
    [HttpPost("refresh")]
    [AllowAnonymous]
    [EnableCors(CorsPolicies.OAuthFrontend)]
    [EnableRateLimiting("refresh")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<LoginResponse>> Refresh(CancellationToken cancellationToken)
    {
        string refreshToken = Request.Cookies[_sessionOptions.Value.RefreshCookieName] ?? string.Empty;

        try
        {
            LoginResponse response = await _mediator.Send(
                new RefreshSessionCommand { RefreshToken = refreshToken },
                cancellationToken);

            SetRefreshCookieIfPresent(response.RefreshToken, response.RefreshTokenExpiresAt);

            return Ok(response);
        }
        catch (AppException exception)
        {
            if (exception.Code != IdentityErrorCodes.SessionRefreshConflict)
            {
                DeleteRefreshCookie();
            }

            throw;
        }
    }

    /// <summary>
    /// Revokes the session of the access token and the session identified by the refresh cookie,
    /// when present, and clears the cookie.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>No content.</returns>
    [HttpPost("logout")]
    [AllowAnonymous]
    [EnableCors(CorsPolicies.OAuthFrontend)]
    [EnableRateLimiting("logout")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        string? refreshToken = Request.Cookies[_sessionOptions.Value.RefreshCookieName];
        Guid? userId = UserContext.UserId;
        Guid? sessionId = CurrentSessionId;

        await _mediator.Send(
            new LogoutCommand
            {
                RefreshToken = refreshToken,
                UserId = userId,
                SessionId = sessionId,
            },
            cancellationToken);

        DeleteRefreshCookie();

        return NoContent();
    }

    /// <summary>
    /// Change the password of the current local user and revoke existing tokens.
    /// </summary>
    /// <param name="request">Current and new password.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>No content on success.</returns>
    [HttpPost("change-password")]
    [Authorize]
    [EnableRateLimiting("change-password")]
    [EnableCors(CorsPolicies.OAuthFrontend)]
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

        DeleteRefreshCookie();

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

        Guid? sessionId = CurrentSessionId;

        CreateTenantResponse response = await _mediator.Send(
            new CreateTenantCommand
            {
                UserId = userId,
                TenantName = request.TenantName,
                CurrentTenantId = currentTenantId,
                SessionId = sessionId,
            },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Starts an OAuth 2.0 authorization-code login. Generates server-side state and PKCE verifier,
    /// stores them and the browser binding hash, sets the HttpOnly binding cookie and redirects
    /// the browser to the provider. The redirect URI comes from server configuration only.
    /// </summary>
    /// <param name="provider">Provider route segment: yandex or google.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Redirect to the provider authorization endpoint.</returns>
    [HttpGet("{provider}/authorize")]
    [AllowAnonymous]
    [EnableRateLimiting("oauth-authorize")]
    public async Task<IActionResult> OAuthAuthorize(
        [FromRoute] string provider,
        CancellationToken cancellationToken)
    {
        OAuthProviderKind providerKind = ParseProvider(provider);
        StartOAuthLoginResponse response = await _mediator.Send(
            new StartOAuthLoginCommand { Provider = providerKind },
            cancellationToken);

        OAuthOptions options = _oauthOptions.Value;

        Response.Cookies.Append(
            options.BindingCookieName,
            response.BindingToken,
            new CookieOptions
            {
                HttpOnly = true,
                Secure = options.SecureCookies,
                SameSite = SameSiteMode.Lax,
                Path = "/api/auth",
                IsEssential = true,
                // A callback can succeed just before the state expires and then issue a ticket
                // that still requires this browser binding for exchange.
                MaxAge = options.StateLifetime + options.TicketLifetime,
            });

        return Redirect(response.AuthorizationUrl);
    }

    /// <summary>
    /// Completes the OAuth 2.0 authorization-code flow on the server. Validates and consumes the
    /// state against the HttpOnly binding cookie, exchanges the code, and redirects to the frontend
    /// callback with a one-time ticket (never the provider code or a JWT).
    /// </summary>
    /// <param name="provider">Provider route segment: yandex or google.</param>
    /// <param name="code">Authorization code supplied by the provider.</param>
    /// <param name="state">State supplied by the provider.</param>
    /// <param name="error">Provider error code, when the user cancelled or the provider failed.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Redirect to the frontend callback URL.</returns>
    [HttpGet("{provider}/callback")]
    [AllowAnonymous]
    [EnableRateLimiting("oauth-callback")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> OAuthCallback(
        [FromRoute] string provider,
        [FromQuery] string? code,
        [FromQuery] string? state,
        [FromQuery] string? error,
        CancellationToken cancellationToken)
    {
        OAuthProviderKind providerKind = ParseProvider(provider);
        OAuthOptions options = _oauthOptions.Value;
        OAuthProviderOptions providerOptions = options.GetProvider(providerKind);

        if (string.IsNullOrWhiteSpace(providerOptions.FrontendCallbackUrl))
        {
            throw new AppException(IdentityErrorCodes.OAuthProviderNotConfigured);
        }

        string? bindingToken = Request.Cookies[options.BindingCookieName];

        if (!string.IsNullOrWhiteSpace(error))
        {
            string providerError = string.Equals(error, "access_denied", StringComparison.OrdinalIgnoreCase)
                ? "oauth_denied"
                : "oauth_failed";

            return RedirectWithError(providerOptions.FrontendCallbackUrl, providerError);
        }

        if (string.IsNullOrWhiteSpace(code)
            || string.IsNullOrWhiteSpace(state)
            || string.IsNullOrWhiteSpace(bindingToken))
        {
            return RedirectWithError(providerOptions.FrontendCallbackUrl, "oauth_state_invalid");
        }

        try
        {
            CompleteOAuthCallbackResponse response = await _mediator.Send(
                new CompleteOAuthCallbackCommand
                {
                    Provider = providerKind,
                    Code = code,
                    State = state,
                    BindingToken = bindingToken,
                },
                cancellationToken);

            return Redirect(QueryHelpers.AddQueryString(
                providerOptions.FrontendCallbackUrl,
                "ticket",
                response.Ticket));
        }
        catch (AppException exception)
        {
            _logger.LogWarning(exception, "OAuth callback failed for {Provider}.", providerKind);

            string errorCode = exception.Code == IdentityErrorCodes.OAuthStateInvalid
                ? "oauth_state_invalid"
                : exception.Code == IdentityErrorCodes.OAuthProviderNotConfigured
                    ? "oauth_provider_unavailable"
                    : "oauth_failed";

            return RedirectWithError(providerOptions.FrontendCallbackUrl, errorCode);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogError(exception, "Unexpected OAuth callback failure for {Provider}.", providerKind);

            return RedirectWithError(providerOptions.FrontendCallbackUrl, "oauth_failed");
        }
    }

    /// <summary>
    /// Exchanges the one-time ticket from the OAuth callback redirect for a local session (JWT).
    /// </summary>
    /// <param name="request">Ticket issued by the callback.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Login result with JWT token.</returns>
    [HttpPost("oauth/exchange")]
    [AllowAnonymous]
    [EnableRateLimiting("oauth-exchange")]
    [EnableCors(CorsPolicies.OAuthFrontend)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<LoginResponse>> ExchangeOAuthTicket(
        [FromBody] OAuthExchangeRequest request,
        CancellationToken cancellationToken)
    {
        OAuthOptions options = _oauthOptions.Value;
        string? bindingToken = Request.Cookies[options.BindingCookieName];

        try
        {
            LoginResponse response = await _mediator.Send(
                new ExchangeOAuthLoginTicketCommand
                {
                    Ticket = request.Ticket,
                    BindingToken = bindingToken ?? string.Empty,
                },
                cancellationToken);

            SetRefreshCookieIfPresent(response.RefreshToken, response.RefreshTokenExpiresAt);

            return Ok(response);
        }
        finally
        {
            Response.Cookies.Delete(
                options.BindingCookieName,
                new CookieOptions { Path = "/api/auth" });
        }
    }

    private void SetRefreshCookieIfPresent(string? refreshToken, DateTimeOffset? expiresAt)
    {
        if (string.IsNullOrWhiteSpace(refreshToken) || !expiresAt.HasValue)
        {
            return;
        }

        SessionOptions options = _sessionOptions.Value;

        Response.Cookies.Append(
            options.RefreshCookieName,
            refreshToken,
            new CookieOptions
            {
                HttpOnly = true,
                Secure = options.SecureCookies,
                SameSite = SameSiteMode.Lax,
                Path = "/api/auth",
                IsEssential = true,
                Expires = expiresAt.Value,
            });
    }

    private void DeleteRefreshCookie()
    {
        Response.Cookies.Delete(
            _sessionOptions.Value.RefreshCookieName,
            new CookieOptions { Path = "/api/auth" });
    }

    private static OAuthProviderKind ParseProvider(string provider)
    {
        if (string.Equals(provider, "yandex", StringComparison.OrdinalIgnoreCase))
        {
            return OAuthProviderKind.Yandex;
        }

        if (string.Equals(provider, "google", StringComparison.OrdinalIgnoreCase))
        {
            return OAuthProviderKind.Google;
        }

        throw new AppException(ErrorCodes.Common.NotFound);
    }

    private IActionResult RedirectWithError(string frontendCallbackUrl, string errorCode)
    {
        // The binding cookie is kept only while a ticket is pending exchange; on a failed callback
        // there is nothing to bind, so it is removed.
        Response.Cookies.Delete(
            _oauthOptions.Value.BindingCookieName,
            new CookieOptions { Path = "/api/auth" });

        return Redirect(QueryHelpers.AddQueryString(frontendCallbackUrl, "error", errorCode));
    }
}

/// <summary>
/// Request model for exchanging an OAuth login ticket for a session.
/// </summary>
public class OAuthExchangeRequest
{
    /// <summary>
    /// Gets or sets the one-time ticket received on the frontend callback route.
    /// </summary>
    public string Ticket { get; set; } = default!;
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
