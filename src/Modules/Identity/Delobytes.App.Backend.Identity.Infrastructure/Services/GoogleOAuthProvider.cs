using System.Text.Json.Serialization;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Application.Models;
using Delobytes.App.Backend.Identity.Application.Options;

namespace Delobytes.App.Backend.Identity.Infrastructure.Services;

/// <summary>
/// Google OAuth 2.0 provider with PKCE S256. Endpoints and scope come from configuration.
/// </summary>
internal sealed class GoogleOAuthProvider : IOAuthProvider
{
    private readonly HttpClient _httpClient;
    private readonly string _clientId;
    private readonly string _clientSecret;
    private readonly OAuthProviderOptions _options;

    public GoogleOAuthProvider(
        HttpClient httpClient,
        string clientId,
        string clientSecret,
        OAuthProviderOptions options)
    {
        _httpClient = httpClient;
        _clientId = clientId;
        _clientSecret = clientSecret;
        _options = options;
    }

    /// <inheritdoc/>
    public OAuthProviderKind Kind => OAuthProviderKind.Google;

    /// <inheritdoc/>
    public string IdentityProviderName => "GoogleID";

    /// <inheritdoc/>
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(_clientId)
        && !string.IsNullOrWhiteSpace(_clientSecret)
        && _options.IsConfigured;

    /// <inheritdoc/>
    public string RedirectUri => _options.RedirectUri;

    /// <inheritdoc/>
    public string FrontendCallbackUrl => _options.FrontendCallbackUrl;

    /// <inheritdoc/>
    public string BuildAuthorizationUrl(string state, string codeChallenge)
    {
        return OAuthHttp.BuildAuthorizationUrl(
            _options.AuthorizeEndpoint,
            _clientId,
            _options.RedirectUri,
            _options.Scope,
            state,
            codeChallenge);
    }

    /// <inheritdoc/>
    public async Task<OAuthUserInfo> AuthorizeAsync(
        string code,
        string redirectUri,
        string codeVerifier,
        CancellationToken cancellationToken)
    {
        string accessToken = await OAuthHttp.ExchangeCodeAsync(
            _httpClient,
            _options.TokenEndpoint,
            _clientId,
            _clientSecret,
            "Google",
            code,
            redirectUri,
            codeVerifier,
            cancellationToken);

        GoogleUserInfoResponse userInfo = await OAuthHttp.GetUserInfoAsync<GoogleUserInfoResponse>(
            _httpClient,
            _options.UserInfoEndpoint,
            "Bearer",
            accessToken,
            "Google",
            cancellationToken);

        string email = userInfo.Email ?? string.Empty;

        return new OAuthUserInfo
        {
            ExternalId = userInfo.Sub,
            Email = email,
            EmailVerified = userInfo.EmailVerified == true && !string.IsNullOrWhiteSpace(email),
        };
    }

    private sealed class GoogleUserInfoResponse
    {
        [JsonPropertyName("sub")]
        public string Sub { get; set; } = default!;

        [JsonPropertyName("email")]
        public string? Email { get; set; }

        [JsonPropertyName("email_verified")]
        public bool? EmailVerified { get; set; }
    }
}
