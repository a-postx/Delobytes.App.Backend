using Delobytes.App.Backend.Identity.Application.Models;
using MediatR;

namespace Delobytes.App.Backend.Identity.Application.Commands;

/// <summary>
/// Starts an OAuth 2.0 authorization-code login: creates the server-side state and PKCE verifier
/// and returns the provider authorization URL and the browser-binding token for the cookie.
/// </summary>
public class StartOAuthLoginCommand : IRequest<StartOAuthLoginResponse>
{
    /// <summary>
    /// Gets or sets the provider kind.
    /// </summary>
    public OAuthProviderKind Provider { get; set; }
}

/// <summary>
/// Result of starting an OAuth login.
/// </summary>
public class StartOAuthLoginResponse
{
    /// <summary>
    /// Gets or sets the absolute provider authorization URL.
    /// </summary>
    public string AuthorizationUrl { get; set; } = default!;

    /// <summary>
    /// Gets or sets the raw binding token that the controller places in an HttpOnly cookie.
    /// </summary>
    public string BindingToken { get; set; } = default!;
}

/// <summary>
/// Completes the OAuth callback on the server: validates and consumes the state, exchanges the
/// code with the stored PKCE verifier, and issues a one-time login ticket for the frontend.
/// </summary>
public class CompleteOAuthCallbackCommand : IRequest<CompleteOAuthCallbackResponse>
{
    /// <summary>
    /// Gets or sets the provider kind.
    /// </summary>
    public OAuthProviderKind Provider { get; set; }

    /// <summary>
    /// Gets or sets the authorization code from the provider redirect.
    /// </summary>
    public string Code { get; set; } = default!;

    /// <summary>
    /// Gets or sets the state from the provider redirect.
    /// </summary>
    public string State { get; set; } = default!;

    /// <summary>
    /// Gets or sets the binding token read from the HttpOnly cookie.
    /// </summary>
    public string BindingToken { get; set; } = default!;
}

/// <summary>
/// Result of a completed OAuth callback.
/// </summary>
public class CompleteOAuthCallbackResponse
{
    /// <summary>
    /// Gets or sets the raw one-time ticket the frontend exchanges for a session.
    /// </summary>
    public string Ticket { get; set; } = default!;
}

/// <summary>
/// Exchanges a one-time OAuth login ticket for a local session (JWT).
/// </summary>
public class ExchangeOAuthLoginTicketCommand : IRequest<LoginResponse>
{
    /// <summary>
    /// Gets or sets the raw ticket issued by the callback.
    /// </summary>
    public string Ticket { get; set; } = default!;

    /// <summary>
    /// Gets or sets the browser-binding token from the HttpOnly cookie. The ticket is redeemable
    /// only by the browser that completed the provider callback.
    /// </summary>
    public string BindingToken { get; set; } = default!;
}
