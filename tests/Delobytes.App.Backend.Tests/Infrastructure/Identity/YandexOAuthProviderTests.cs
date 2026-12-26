using System.Net;
using System.Text;
using Delobytes.App.Backend.Identity.Application.Models;
using Delobytes.App.Backend.Identity.Application.Options;
using Delobytes.App.Backend.Identity.Infrastructure.Services;
using Delobytes.Testing;
using FluentAssertions;

namespace Delobytes.App.Backend.Tests.Infrastructure.Identity;

public class YandexOAuthProviderTests
{
    private const string AuthorizeEndpoint = "https://oauth.yandex.ru/authorize";
    private const string TokenEndpoint = "https://oauth.yandex.ru/token";
    private const string UserInfoEndpoint = "https://login.yandex.ru/info?format=json";
    private const string ClientId = "yandex-client-id";
    private const string ClientSecret = "yandex-client-secret";
    private const string RedirectUri = "https://api.example.com/api/auth/yandex/callback";
    private const string FrontendCallbackUri = "https://app.example.com/auth/yandex/callback";
    private const string CodeVerifier = "code-verifier";

    private readonly StubHttpMessageHandler _handler;
    private readonly OAuthProviderOptions _options;
    private readonly YandexOAuthProvider _provider;

    public YandexOAuthProviderTests()
    {
        _handler = new StubHttpMessageHandler();
        _options = new OAuthOptions().Yandex;
        _options.RedirectUri = RedirectUri;
        _options.FrontendCallbackUrl = FrontendCallbackUri;
        _provider = new YandexOAuthProvider(new HttpClient(_handler), ClientId, ClientSecret, _options);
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
    public void ProviderMetadata_IdentifiesYandexAccountsAndServerControlledUris()
    {
        _provider.Kind.Should().Be(OAuthProviderKind.Yandex);
        _provider.IdentityProviderName.Should().Be("YandexID");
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
        query["scope"].Should().Be("login:info login:email");
        query["state"].Should().Be("the-state");
        query["code_challenge"].Should().Be("the-challenge");
        query["code_challenge_method"].Should().Be("S256");
    }

    [Fact]
    public void IsConfigured_WhenRedirectUriMissing_IsFalse()
    {
        // Arrange
        OAuthProviderOptions options = new OAuthOptions().Yandex;
        options.FrontendCallbackUrl = FrontendCallbackUri;

        // Act
        YandexOAuthProvider provider = new YandexOAuthProvider(new HttpClient(_handler), ClientId, ClientSecret, options);

        // Assert
        provider.IsConfigured.Should().BeFalse();
    }

    [Fact]
    public void IsConfigured_WhenClientIdMissing_IsFalse()
    {
        // Act
        YandexOAuthProvider provider = new YandexOAuthProvider(new HttpClient(_handler), string.Empty, ClientSecret, _options);

        // Assert
        provider.IsConfigured.Should().BeFalse();
    }

    [Fact]
    public async Task AuthorizeAsync_PostsAuthorizationCodeGrantWithPkceAndReturnsNormalizedUserInfo()
    {
        // Arrange
        _handler.Enqueue(JsonResponse("{\"access_token\":\"yandex-access-token\",\"token_type\":\"bearer\"}"));
        _handler.Enqueue(JsonResponse("{\"id\":\"yandex-id-001\",\"login\":\"ivan.yandex\",\"default_email\":\"ivan@yandex.ru\"}"));

        // Act
        OAuthUserInfo userInfo = await _provider.AuthorizeAsync("auth-code", RedirectUri, CodeVerifier, CancellationToken.None);

        // Assert
        userInfo.ExternalId.Should().Be("yandex-id-001");
        userInfo.Email.Should().Be("ivan@yandex.ru");

        // Yandex ID exposes no verification flag; the provider treats the address as confirmed.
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
        userInfoRequest.Authorization.Should().Be("OAuth yandex-access-token");
    }

    [Fact]
    public async Task AuthorizeAsync_WhenDefaultEmailMissing_ReturnsEmptyEmail()
    {
        // Arrange
        _handler.Enqueue(JsonResponse("{\"access_token\":\"yandex-access-token\"}"));
        _handler.Enqueue(JsonResponse("{\"id\":\"yandex-id-002\",\"login\":\"no-email\"}"));

        // Act
        OAuthUserInfo userInfo = await _provider.AuthorizeAsync("auth-code", RedirectUri, CodeVerifier, CancellationToken.None);

        // Assert
        userInfo.ExternalId.Should().Be("yandex-id-002");
        userInfo.Email.Should().BeEmpty();
        userInfo.EmailVerified.Should().BeTrue();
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
            .WithMessage("Yandex OAuth returned an empty token response.");
    }

    [Fact]
    public async Task AuthorizeAsync_WhenUserInfoReturnsErrorStatus_ThrowsHttpRequestException()
    {
        // Arrange
        _handler.Enqueue(JsonResponse("{\"access_token\":\"yandex-access-token\"}"));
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
        _handler.Enqueue(JsonResponse("{\"access_token\":\"yandex-access-token\"}"));
        _handler.Enqueue(JsonResponse("null"));

        // Act
        Func<Task> act = async () => await _provider.AuthorizeAsync("auth-code", RedirectUri, CodeVerifier, CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("Yandex ID returned an empty user-info response.");
    }
}
