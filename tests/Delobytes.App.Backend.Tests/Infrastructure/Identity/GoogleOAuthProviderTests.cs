using System.Net;
using System.Text;
using Delobytes.App.Backend.Identity.Application.Models;
using Delobytes.App.Backend.Identity.Application.Options;
using Delobytes.App.Backend.Identity.Infrastructure.Services;
using Delobytes.Testing;
using FluentAssertions;

namespace Delobytes.App.Backend.Tests.Infrastructure.Identity;

public class GoogleOAuthProviderTests
{
    private const string AuthorizeEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";
    private const string TokenEndpoint = "https://oauth2.googleapis.com/token";
    private const string UserInfoEndpoint = "https://www.googleapis.com/oauth2/v3/userinfo";
    private const string ClientId = "google-client-id";
    private const string ClientSecret = "google-client-secret";
    private const string RedirectUri = "https://api.example.com/api/auth/google/callback";
    private const string FrontendCallbackUri = "https://app.example.com/auth/google/callback";
    private const string CodeVerifier = "code-verifier";

    private readonly StubHttpMessageHandler _handler;
    private readonly OAuthProviderOptions _options;
    private readonly GoogleOAuthProvider _provider;

    public GoogleOAuthProviderTests()
    {
        _handler = new StubHttpMessageHandler();
        _options = new OAuthOptions().Google;
        _options.RedirectUri = RedirectUri;
        _options.FrontendCallbackUrl = FrontendCallbackUri;
        _provider = new GoogleOAuthProvider(new HttpClient(_handler), ClientId, ClientSecret, _options);
    }

    private static HttpResponseMessage JsonResponse(string json)
    {
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
    }

    private static Dictionary<string, string> ParseQuery(string url)
    {
        string query = new Uri(url).Query.TrimStart('?');
        Dictionary<string, string> result = new Dictionary<string, string>();

        foreach (string pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = pair.Split('=', 2);
            result[Uri.UnescapeDataString(parts[0])] = parts.Length > 1 ? Uri.UnescapeDataString(parts[1]) : string.Empty;
        }

        return result;
    }

    [Fact]
    public void ProviderMetadata_IdentifiesGoogleAccountsAndServerControlledUris()
    {
        _provider.Kind.Should().Be(OAuthProviderKind.Google);
        _provider.IdentityProviderName.Should().Be("GoogleID");
        _provider.IsConfigured.Should().BeTrue();
        _provider.RedirectUri.Should().Be(RedirectUri);
        _provider.FrontendCallbackUrl.Should().Be(FrontendCallbackUri);
    }

    [Fact]
    public void BuildAuthorizationUrl_IncludesStatePkceAndServerRedirectUri()
    {
        // Act
        string url = _provider.BuildAuthorizationUrl("the-state", "the-challenge");

        // Assert
        url.Should().StartWith($"{AuthorizeEndpoint}?");
        Dictionary<string, string> query = ParseQuery(url);
        query["response_type"].Should().Be("code");
        query["client_id"].Should().Be(ClientId);
        query["redirect_uri"].Should().Be(RedirectUri);
        query["scope"].Should().Be("openid email");
        query["state"].Should().Be("the-state");
        query["code_challenge"].Should().Be("the-challenge");
        query["code_challenge_method"].Should().Be("S256");
    }

    [Fact]
    public void IsConfigured_WhenFrontendCallbackMissing_IsFalse()
    {
        // Arrange
        OAuthProviderOptions options = new OAuthOptions().Google;
        options.RedirectUri = RedirectUri;

        // Act
        GoogleOAuthProvider provider = new GoogleOAuthProvider(new HttpClient(_handler), ClientId, ClientSecret, options);

        // Assert
        provider.IsConfigured.Should().BeFalse();
    }

    [Fact]
    public void IsConfigured_WhenClientSecretMissing_IsFalse()
    {
        // Act
        GoogleOAuthProvider provider = new GoogleOAuthProvider(new HttpClient(_handler), ClientId, string.Empty, _options);

        // Assert
        provider.IsConfigured.Should().BeFalse();
    }

    [Fact]
    public async Task AuthorizeAsync_PostsAuthorizationCodeGrantWithPkceAndReturnsNormalizedUserInfo()
    {
        // Arrange
        _handler.Enqueue(JsonResponse("{\"access_token\":\"google-access-token\",\"token_type\":\"Bearer\",\"expires_in\":3600}"));
        _handler.Enqueue(JsonResponse("{\"sub\":\"google-sub-001\",\"email\":\"ivan@gmail.com\",\"email_verified\":true}"));

        // Act
        OAuthUserInfo userInfo = await _provider.AuthorizeAsync("auth-code", RedirectUri, CodeVerifier, CancellationToken.None);

        // Assert
        userInfo.ExternalId.Should().Be("google-sub-001");
        userInfo.Email.Should().Be("ivan@gmail.com");
        userInfo.EmailVerified.Should().BeTrue();

        _handler.Requests.Should().HaveCount(2);

        RecordedHttpRequest tokenRequest = _handler.Requests[0];
        tokenRequest.Method.Should().Be(HttpMethod.Post);
        tokenRequest.RequestUri.Should().Be(new Uri(TokenEndpoint));

        Dictionary<string, string> form = StubHttpMessageHandler.ParseForm(tokenRequest.Content!);
        form["grant_type"].Should().Be("authorization_code");
        form["code"].Should().Be("auth-code");
        form["client_id"].Should().Be(ClientId);
        form["client_secret"].Should().Be(ClientSecret);
        form["redirect_uri"].Should().Be(RedirectUri);
        form["code_verifier"].Should().Be(CodeVerifier);

        RecordedHttpRequest userInfoRequest = _handler.Requests[1];
        userInfoRequest.Method.Should().Be(HttpMethod.Get);
        userInfoRequest.RequestUri.Should().Be(new Uri(UserInfoEndpoint));
        userInfoRequest.Authorization.Should().Be("Bearer google-access-token");
    }

    [Fact]
    public async Task AuthorizeAsync_WhenEmailMissing_ReturnsEmptyEmail()
    {
        // Arrange
        _handler.Enqueue(JsonResponse("{\"access_token\":\"google-access-token\"}"));
        _handler.Enqueue(JsonResponse("{\"sub\":\"google-sub-002\"}"));

        // Act
        OAuthUserInfo userInfo = await _provider.AuthorizeAsync("auth-code", RedirectUri, CodeVerifier, CancellationToken.None);

        // Assert
        userInfo.ExternalId.Should().Be("google-sub-002");
        userInfo.Email.Should().BeEmpty();
        userInfo.EmailVerified.Should().BeFalse();
    }

    [Fact]
    public async Task AuthorizeAsync_WhenEmailNotVerified_ReturnsUnverifiedEmail()
    {
        // Arrange
        _handler.Enqueue(JsonResponse("{\"access_token\":\"google-access-token\"}"));
        _handler.Enqueue(JsonResponse("{\"sub\":\"google-sub-003\",\"email\":\"ivan@gmail.com\",\"email_verified\":false}"));

        // Act
        OAuthUserInfo userInfo = await _provider.AuthorizeAsync("auth-code", RedirectUri, CodeVerifier, CancellationToken.None);

        // Assert
        userInfo.ExternalId.Should().Be("google-sub-003");
        userInfo.Email.Should().Be("ivan@gmail.com");
        userInfo.EmailVerified.Should().BeFalse();
    }

    [Fact]
    public async Task AuthorizeAsync_WhenEmailVerifiedFlagMissing_ReturnsUnverifiedEmail()
    {
        // Arrange
        _handler.Enqueue(JsonResponse("{\"access_token\":\"google-access-token\"}"));
        _handler.Enqueue(JsonResponse("{\"sub\":\"google-sub-004\",\"email\":\"ivan@gmail.com\"}"));

        // Act
        OAuthUserInfo userInfo = await _provider.AuthorizeAsync("auth-code", RedirectUri, CodeVerifier, CancellationToken.None);

        // Assert
        userInfo.Email.Should().Be("ivan@gmail.com");
        userInfo.EmailVerified.Should().BeFalse();
    }

    [Fact]
    public async Task AuthorizeAsync_WhenEmailVerifiedButEmailMissing_ReturnsUnverifiedEmail()
    {
        // Arrange
        _handler.Enqueue(JsonResponse("{\"access_token\":\"google-access-token\"}"));
        _handler.Enqueue(JsonResponse("{\"sub\":\"google-sub-005\",\"email_verified\":true}"));

        // Act
        OAuthUserInfo userInfo = await _provider.AuthorizeAsync("auth-code", RedirectUri, CodeVerifier, CancellationToken.None);

        // Assert
        userInfo.ExternalId.Should().Be("google-sub-005");
        userInfo.Email.Should().BeEmpty();
        userInfo.EmailVerified.Should().BeFalse();
    }

    [Fact]
    public async Task AuthorizeAsync_WhenTokenEndpointReturnsErrorStatus_ThrowsHttpRequestException()
    {
        // Arrange
        _handler.Enqueue(new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent("{\"error\":\"invalid_grant\"}", Encoding.UTF8, "application/json"),
        });

        // Act
        Func<Task> act = async () => await _provider.AuthorizeAsync("bad-code", RedirectUri, CodeVerifier, CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<HttpRequestException>();
    }

    [Fact]
    public async Task AuthorizeAsync_WhenTokenResponseBodyIsNull_ThrowsInvalidOperationException()
    {
        // Arrange
        _handler.Enqueue(JsonResponse("null"));

        // Act
        Func<Task> act = async () => await _provider.AuthorizeAsync("auth-code", RedirectUri, CodeVerifier, CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("Google OAuth returned an empty token response.");
    }

    [Fact]
    public async Task AuthorizeAsync_WhenUserInfoReturnsErrorStatus_ThrowsHttpRequestException()
    {
        // Arrange
        _handler.Enqueue(JsonResponse("{\"access_token\":\"google-access-token\"}"));
        _handler.Enqueue(new HttpResponseMessage(HttpStatusCode.Unauthorized));

        // Act
        Func<Task> act = async () => await _provider.AuthorizeAsync("auth-code", RedirectUri, CodeVerifier, CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<HttpRequestException>();
    }

    [Fact]
    public async Task AuthorizeAsync_WhenUserInfoResponseBodyIsNull_ThrowsInvalidOperationException()
    {
        // Arrange
        _handler.Enqueue(JsonResponse("{\"access_token\":\"google-access-token\"}"));
        _handler.Enqueue(JsonResponse("null"));

        // Act
        Func<Task> act = async () => await _provider.AuthorizeAsync("auth-code", RedirectUri, CodeVerifier, CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("Google returned an empty user-info response.");
    }
}
