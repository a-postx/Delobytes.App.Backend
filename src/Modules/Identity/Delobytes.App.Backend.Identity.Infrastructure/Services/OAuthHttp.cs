using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Delobytes.App.Backend.Identity.Infrastructure.Services;

/// <summary>
/// Shared OAuth 2.0 HTTP steps: building the authorization URL with PKCE, authorization-code
/// exchange and bearer-style user-info retrieval. Providers share the same grant shape; only
/// endpoints and the user-info scheme differ.
/// </summary>
internal static class OAuthHttp
{
    private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
    {
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>
    /// Builds the provider authorization URL including state and PKCE S256 parameters.
    /// </summary>
    /// <param name="authorizeEndpoint">Provider authorization endpoint.</param>
    /// <param name="clientId">OAuth client identifier.</param>
    /// <param name="redirectUri">Server-configured redirect URI.</param>
    /// <param name="scope">Requested scope.</param>
    /// <param name="state">Opaque server-issued state.</param>
    /// <param name="codeChallenge">PKCE S256 code challenge.</param>
    /// <returns>Absolute authorization URL.</returns>
    public static string BuildAuthorizationUrl(
        string authorizeEndpoint,
        string clientId,
        string redirectUri,
        string scope,
        string state,
        string codeChallenge)
    {
        List<string> parameters = new List<string>
        {
            "response_type=code",
            $"client_id={Uri.EscapeDataString(clientId)}",
            $"redirect_uri={Uri.EscapeDataString(redirectUri)}",
            $"scope={Uri.EscapeDataString(scope)}",
            $"state={Uri.EscapeDataString(state)}",
            $"code_challenge={Uri.EscapeDataString(codeChallenge)}",
            "code_challenge_method=S256",
        };

        string separator = authorizeEndpoint.Contains('?') ? "&" : "?";

        return $"{authorizeEndpoint}{separator}{string.Join("&", parameters)}";
    }

    /// <summary>
    /// Posts an authorization-code grant with the PKCE verifier and returns the provider access token.
    /// </summary>
    public static async Task<string> ExchangeCodeAsync(
        HttpClient httpClient,
        string tokenEndpoint,
        string clientId,
        string clientSecret,
        string providerName,
        string code,
        string redirectUri,
        string codeVerifier,
        CancellationToken cancellationToken)
    {
        Dictionary<string, string> formData = new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["client_id"] = clientId,
            ["client_secret"] = clientSecret,
            ["redirect_uri"] = redirectUri,
            ["code_verifier"] = codeVerifier,
        };

        using FormUrlEncodedContent content = new FormUrlEncodedContent(formData);

        HttpResponseMessage response = await httpClient.PostAsync(tokenEndpoint, content, cancellationToken);

        response.EnsureSuccessStatusCode();

        string json = await response.Content.ReadAsStringAsync(cancellationToken);

        OAuthTokenResponse tokenResponse = JsonSerializer.Deserialize<OAuthTokenResponse>(json, JsonOptions)
            ?? throw new InvalidOperationException($"{providerName} OAuth returned an empty token response.");

        return tokenResponse.AccessToken;
    }

    /// <summary>
    /// Calls a user-info endpoint with the given authorization scheme and returns the raw payload.
    /// </summary>
    /// <typeparam name="TResponse">Shape the provider's user-info payload is read into.</typeparam>
    public static async Task<TResponse> GetUserInfoAsync<TResponse>(
        HttpClient httpClient,
        string userInfoEndpoint,
        string authorizationScheme,
        string accessToken,
        string providerName,
        CancellationToken cancellationToken)
        where TResponse : class
    {
        using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, userInfoEndpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue(authorizationScheme, accessToken);

        HttpResponseMessage response = await httpClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();

        string json = await response.Content.ReadAsStringAsync(cancellationToken);

        return JsonSerializer.Deserialize<TResponse>(json, JsonOptions)
            ?? throw new InvalidOperationException($"{providerName} returned an empty user-info response.");
    }

    private sealed class OAuthTokenResponse
    {
        [JsonPropertyName("access_token")]
        public string AccessToken { get; set; } = default!;
    }
}
