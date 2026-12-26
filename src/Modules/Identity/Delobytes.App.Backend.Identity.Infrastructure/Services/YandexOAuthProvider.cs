using System.Text.Json.Serialization;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Application.Models;
using Delobytes.App.Backend.Identity.Application.Options;

namespace Delobytes.App.Backend.Identity.Infrastructure.Services;

/// <summary>
/// Yandex ID OAuth 2.0 provider with PKCE S256. Endpoints and scope come from configuration.
/// </summary>
internal sealed class YandexOAuthProvider : IOAuthProvider
{
    private readonly HttpClient _httpClient;
    private readonly string _clientId;
    private readonly string _clientSecret;
    private readonly OAuthProviderOptions _options;

    public YandexOAuthProvider(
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
    public OAuthProviderKind Kind => OAuthProviderKind.Yandex;

    /// <inheritdoc/>
    public string IdentityProviderName => "YandexID";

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
            "Yandex",
            code,
            redirectUri,
            codeVerifier,
            cancellationToken);

        YandexUserInfoResponse userInfo = await OAuthHttp.GetUserInfoAsync<YandexUserInfoResponse>(
            _httpClient,
            _options.UserInfoEndpoint,
            "OAuth",
            accessToken,
            "Yandex ID",
            cancellationToken);

        return new OAuthUserInfo
        {
            ExternalId = userInfo.Id,
            Email = userInfo.DefaultEmail ?? string.Empty,

            // Yandex ID exposes no email-verification flag in /info; the product treats the
            // provider's default email as confirmed.
            EmailVerified = true,
        };
    }

    private sealed class YandexUserInfoResponse
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = default!;

        [JsonPropertyName("default_email")]
        public string? DefaultEmail { get; set; }
    }
}
