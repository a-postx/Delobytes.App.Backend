using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Domain.Entities;
using Delobytes.App.Backend.Identity.Infrastructure.Persistence;
using Delobytes.AspNetCore.Logging;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Delobytes.App.Backend.Tests.Api;

/// <summary>
/// End-to-end refresh-token session flow over the real HTTP pipeline: HttpOnly cookie,
/// rotation and reuse detection, logout, active session listing and revocation.
/// </summary>
public sealed class AuthSessionApiTests : IClassFixture<AuthApiHost>
{
    private const string Password = "Secret123!Ab";
    private const string OfferVersion = "06.12.2026";
    private const string PrivacyPolicyVersion = "06.12.2026";
    private const string RefreshCookieName = "delobytes_refresh";

    private readonly AuthApiHost _host;

    public AuthSessionApiTests(AuthApiHost host)
    {
        _host = host;
    }

    [Fact]
    public async Task Post_Register_DoesNotSetRefreshCookieOrReturnToken()
    {
        // Act
        using HttpResponseMessage response = await PostJsonAsync(
            "/api/auth/register",
            new
            {
                email = UniqueEmail("cookie"),
                password = Password,
                offerVersion = OfferVersion,
                privacyPolicyVersion = PrivacyPolicyVersion,
            });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        response.Headers.TryGetValues("Set-Cookie", out _).Should().BeFalse();

        JsonElement body = await ReadJsonAsync(response);
        body.GetProperty("accessToken").ValueKind.Should().Be(JsonValueKind.Null);
        body.GetProperty("userId").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task Post_Login_SetsHttpOnlyRefreshCookieWhoseTokenIsNotInBody()
    {
        // Arrange
        string email = UniqueEmail("cookie-login");
        using HttpResponseMessage register = await PostJsonAsync(
            "/api/auth/register",
            new { email, password = Password, offerVersion = OfferVersion, privacyPolicyVersion = PrivacyPolicyVersion });
        register.StatusCode.Should().Be(HttpStatusCode.Accepted);

        // Act
        using HttpResponseMessage response = await PostJsonAsync(
            "/api/auth/login",
            new { email, password = Password, offerVersion = OfferVersion, privacyPolicyVersion = PrivacyPolicyVersion });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Headers.CacheControl.Should().NotBeNull();
        response.Headers.CacheControl!.NoStore.Should().BeTrue();

        string setCookie = GetRefreshSetCookie(response);
        setCookie.Should().ContainEquivalentOf("httponly");
        setCookie.Should().ContainEquivalentOf("samesite=lax");
        setCookie.Should().Contain("path=/api/auth");
        setCookie.Should().NotContainEquivalentOf("secure");

        string body = await response.Content.ReadAsStringAsync();
        string rawToken = GetRefreshCookie(response).Split('=', 2)[1];
        body.Should().NotContain("refreshToken");
        body.Should().NotContain(rawToken);
        body.Should().Contain("accessToken");
    }

    [Fact]
    public async Task Post_Refresh_RotatesCookieAndImmediateReplayReturnsConflictWithoutClearingCookie()
    {
        // Arrange
        (string accessToken, string cookie) = await RegisterWithSessionAsync("rotate");
        accessToken.Should().NotBeNullOrWhiteSpace();

        // Act: first refresh rotates the cookie.
        using HttpResponseMessage first = await PostWithoutBodyAsync("/api/auth/refresh", cookie);
        first.StatusCode.Should().Be(HttpStatusCode.OK);

        string rotatedCookie = GetRefreshCookie(first);
        rotatedCookie.Should().NotBe(cookie);

        JsonElement firstBody = await ReadJsonAsync(first);
        firstBody.GetProperty("accessToken").GetString().Should().NotBeNullOrWhiteSpace();

        // Act: replaying the consumed cookie right away is a concurrent refresh, not theft.
        using HttpResponseMessage replay = await PostWithoutBodyAsync("/api/auth/refresh", cookie);
        replay.StatusCode.Should().Be(HttpStatusCode.Conflict);

        JsonElement replayBody = await ReadJsonAsync(replay);
        replayBody.GetProperty("code").GetString().Should().Be("identity.session.refresh_conflict");
        replay.Headers.TryGetValues("Set-Cookie", out _).Should().BeFalse();

        // Assert: the session stays active and the rotated cookie still works.
        using HttpResponseMessage afterReplay = await PostWithoutBodyAsync("/api/auth/refresh", rotatedCookie);
        afterReplay.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Post_Logout_RevokesSessionAndClearsCookie()
    {
        // Arrange
        (string accessToken, string cookie) = await RegisterWithSessionAsync("logout");
        accessToken.Should().NotBeNullOrWhiteSpace();

        // Act
        using HttpResponseMessage logout = await PostWithoutBodyAsync("/api/auth/logout", cookie);

        // Assert
        logout.StatusCode.Should().Be(HttpStatusCode.NoContent);
        string clearedCookie = GetRefreshSetCookie(logout);
        clearedCookie.Should().Contain("path=/api/auth");
        clearedCookie.Should().ContainEquivalentOf("expires=thu, 01 jan 1970");

        using HttpResponseMessage refresh = await PostWithoutBodyAsync("/api/auth/refresh", cookie);
        refresh.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        string failedCookie = GetRefreshSetCookie(refresh);
        failedCookie.Should().ContainEquivalentOf("expires=thu, 01 jan 1970");

        using HttpResponseMessage sessions = await GetAsync("/api/me/sessions", accessToken);
        sessions.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Post_Logout_WithoutRefreshCookie_RevokesSessionFromBearer()
    {
        // Arrange
        (string accessToken, string cookie) = await RegisterWithSessionAsync("logout-bearer");

        // Act: no refresh cookie, only the access token identifies the session.
        using HttpResponseMessage logout = await PostWithoutBodyAsync(
            "/api/auth/logout",
            cookie: null,
            accessToken: accessToken);

        // Assert
        logout.StatusCode.Should().Be(HttpStatusCode.NoContent);

        using HttpResponseMessage sessions = await GetAsync("/api/me/sessions", accessToken);
        sessions.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using HttpResponseMessage refresh = await PostWithoutBodyAsync("/api/auth/refresh", cookie);
        refresh.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Post_Logout_WithUnknownRefreshCookie_RevokesSessionFromBearer()
    {
        // Arrange
        (string accessToken, string cookie) = await RegisterWithSessionAsync("logout-unknown-cookie");

        // Act
        using HttpResponseMessage logout = await PostWithoutBodyAsync(
            "/api/auth/logout",
            cookie: "delobytes_refresh=unknown-token",
            accessToken: accessToken);

        // Assert
        logout.StatusCode.Should().Be(HttpStatusCode.NoContent);

        using HttpResponseMessage sessions = await GetAsync("/api/me/sessions", accessToken);
        sessions.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using HttpResponseMessage refresh = await PostWithoutBodyAsync("/api/auth/refresh", cookie);
        refresh.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Post_Logout_WithConsumedRefreshCookieAndLiveBearer_RevokesSession()
    {
        // Arrange: rotate the cookie once so the original cookie is consumed while the bearer is live.
        (string accessToken, string cookie) = await RegisterWithSessionAsync("logout-consumed-cookie");
        using HttpResponseMessage rotate = await PostWithoutBodyAsync("/api/auth/refresh", cookie);
        rotate.StatusCode.Should().Be(HttpStatusCode.OK);
        string rotatedCookie = GetRefreshCookie(rotate);

        using HttpResponseMessage beforeLogout = await GetAsync("/api/me/sessions", accessToken);
        beforeLogout.StatusCode.Should().Be(HttpStatusCode.OK);

        // Act
        using HttpResponseMessage logout = await PostWithoutBodyAsync(
            "/api/auth/logout",
            cookie: cookie,
            accessToken: accessToken);

        // Assert
        logout.StatusCode.Should().Be(HttpStatusCode.NoContent);

        using HttpResponseMessage sessions = await GetAsync("/api/me/sessions", accessToken);
        sessions.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using HttpResponseMessage refresh = await PostWithoutBodyAsync("/api/auth/refresh", rotatedCookie);
        refresh.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Post_Logout_WithExpiredRefreshCookieAndLiveBearer_RevokesSession()
    {
        // Arrange: expire only the refresh token, keeping the session and access token active.
        (string accessToken, string cookie) = await RegisterWithSessionAsync("logout-expired-cookie");

        using (IServiceScope scope = _host.Services.CreateScope())
        {
            IdentityDbContext db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            IUserTokenHasher tokenHasher = scope.ServiceProvider.GetRequiredService<IUserTokenHasher>();
            string tokenHash = tokenHasher.Hash(cookie.Split('=', 2)[1]);
            UserRefreshToken token = await db.UserRefreshTokens
                .SingleAsync(candidate => candidate.TokenHash == tokenHash);
            token.ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
        }

        using HttpResponseMessage beforeLogout = await GetAsync("/api/me/sessions", accessToken);
        beforeLogout.StatusCode.Should().Be(HttpStatusCode.OK);

        // Act
        using HttpResponseMessage logout = await PostWithoutBodyAsync(
            "/api/auth/logout",
            cookie: cookie,
            accessToken: accessToken);

        // Assert
        logout.StatusCode.Should().Be(HttpStatusCode.NoContent);

        using HttpResponseMessage sessions = await GetAsync("/api/me/sessions", accessToken);
        sessions.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using HttpResponseMessage refresh = await PostWithoutBodyAsync("/api/auth/refresh", cookie);
        refresh.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Post_Logout_WithRefreshCookieFromAnotherSession_RevokesBothSessions()
    {
        // Arrange: two independent sessions of the same account share one browser cookie jar.
        string email = UniqueEmail("logout-other-session");
        (string firstToken, string firstCookie) = await RegisterWithSessionAsync("logout-other-session", email);

        using HttpResponseMessage login = await PostJsonAsync(
            "/api/auth/login",
            new { email, password = Password, offerVersion = OfferVersion, privacyPolicyVersion = PrivacyPolicyVersion });
        login.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonElement loginBody = await ReadJsonAsync(login);
        string secondToken = loginBody.GetProperty("accessToken").GetString()!;
        string secondCookie = GetRefreshCookie(login);

        // Act: the bearer token belongs to the first session, the cookie to the second.
        using HttpResponseMessage logout = await PostWithoutBodyAsync(
            "/api/auth/logout",
            cookie: secondCookie,
            accessToken: firstToken);

        // Assert: both sessions must be revoked, whichever identifier is present.
        logout.StatusCode.Should().Be(HttpStatusCode.NoContent);

        using HttpResponseMessage firstAccess = await GetAsync("/api/me/sessions", firstToken);
        firstAccess.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using HttpResponseMessage secondAccess = await GetAsync("/api/me/sessions", secondToken);
        secondAccess.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using HttpResponseMessage firstRefresh = await PostWithoutBodyAsync("/api/auth/refresh", firstCookie);
        firstRefresh.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using HttpResponseMessage secondRefresh = await PostWithoutBodyAsync("/api/auth/refresh", secondCookie);
        secondRefresh.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task GetSessions_ListsCurrentSessionAndRevokeEndsItsRefreshToken()
    {
        // Arrange: two independent browser sessions for the same account.
        string email = UniqueEmail("sessions");
        (string firstToken, string firstCookie) = await RegisterWithSessionAsync("sessions", email);
        using HttpResponseMessage login = await PostJsonAsync(
            "/api/auth/login",
            new { email, password = Password, offerVersion = OfferVersion, privacyPolicyVersion = PrivacyPolicyVersion });
        login.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonElement loginBody = await ReadJsonAsync(login);
        string secondToken = loginBody.GetProperty("accessToken").GetString()!;
        string secondCookie = GetRefreshCookie(login);

        Guid firstSessionId = ReadSessionId(firstToken);

        // Act: second session sees both sessions and marks itself current.
        using HttpResponseMessage list = await GetAsync("/api/me/sessions", secondToken);
        list.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonElement listBody = await ReadJsonAsync(list);
        JsonElement[] items = listBody.GetProperty("items").EnumerateArray().ToArray();

        items.Should().HaveCount(2);
        items.Should().Contain(item => item.GetProperty("id").GetGuid() == firstSessionId
            && !item.GetProperty("isCurrent").GetBoolean());
        items.Should().Contain(item => item.GetProperty("isCurrent").GetBoolean());

        // Act: revoke the first session through the second one.
        using HttpResponseMessage revoke = await DeleteAsync($"/api/me/sessions/{firstSessionId}", secondToken);
        revoke.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Assert
        using HttpResponseMessage revokedAccess = await GetAsync("/api/me/sessions", firstToken);
        revokedAccess.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using HttpResponseMessage activeAccess = await GetAsync("/api/me/sessions", secondToken);
        activeAccess.StatusCode.Should().Be(HttpStatusCode.OK);

        using HttpResponseMessage firstRefresh = await PostWithoutBodyAsync("/api/auth/refresh", firstCookie);
        firstRefresh.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using HttpResponseMessage secondRefresh = await PostWithoutBodyAsync("/api/auth/refresh", secondCookie);
        secondRefresh.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GetSessions_SupportsPaginationAndClampsPageSize()
    {
        // Arrange
        string email = UniqueEmail("sessions-page");
        await RegisterWithSessionAsync("sessions-page", email);
        await PostJsonAsync("/api/auth/login", new { email, password = Password });
        await PostJsonAsync("/api/auth/login", new { email, password = Password });

        using HttpResponseMessage latestLogin = await PostJsonAsync(
            "/api/auth/login",
            new { email, password = Password, offerVersion = OfferVersion, privacyPolicyVersion = PrivacyPolicyVersion });
        latestLogin.StatusCode.Should().Be(HttpStatusCode.OK);
        string accessToken = (await ReadJsonAsync(latestLogin)).GetProperty("accessToken").GetString()!;

        // Act
        using HttpResponseMessage first = await GetAsync("/api/me/sessions?page=1&pageSize=2", accessToken);
        using HttpResponseMessage second = await GetAsync("/api/me/sessions?page=2&pageSize=2", accessToken);
        using HttpResponseMessage clamped = await GetAsync("/api/me/sessions?page=1&pageSize=1000", accessToken);

        // Assert
        first.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonElement firstBody = await ReadJsonAsync(first);
        firstBody.GetProperty("items").GetArrayLength().Should().Be(2);
        firstBody.GetProperty("totalCount").GetInt32().Should().Be(4);
        firstBody.GetProperty("page").GetInt32().Should().Be(1);
        firstBody.GetProperty("pageSize").GetInt32().Should().Be(2);
        firstBody.GetProperty("hasMore").GetBoolean().Should().BeTrue();

        JsonElement secondBody = await ReadJsonAsync(second);
        secondBody.GetProperty("items").GetArrayLength().Should().Be(2);
        secondBody.GetProperty("hasMore").GetBoolean().Should().BeFalse();

        JsonElement clampedBody = await ReadJsonAsync(clamped);
        clampedBody.GetProperty("pageSize").GetInt32().Should().Be(100);
    }

    [Fact]
    public async Task Post_Login_AbovePerAccountSessionCreationLimit_Returns429()
    {
        // Arrange: AuthApiHost keeps the default 10 new sessions per 15-minute window.
        string email = UniqueEmail("session-throttle");
        await RegisterWithSessionAsync("session-throttle", email);

        for (int attempt = 2; attempt <= 10; attempt++)
        {
            using HttpResponseMessage allowed = await PostJsonAsync(
                "/api/auth/login",
                new { email, password = Password, offerVersion = OfferVersion, privacyPolicyVersion = PrivacyPolicyVersion });
            allowed.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        // Act
        using HttpResponseMessage rejected = await PostJsonAsync(
            "/api/auth/login",
            new { email, password = Password, offerVersion = OfferVersion, privacyPolicyVersion = PrivacyPolicyVersion });

        // Assert
        rejected.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        JsonElement body = await ReadJsonAsync(rejected);
        body.GetProperty("code").GetString().Should().Be("identity.session.rate_limited");
    }

    [Fact]
    public async Task Post_ChangePassword_RevokesEveryExistingSession()
    {
        // Arrange
        string email = UniqueEmail("password-revoke");
        (string firstToken, string firstCookie) = await RegisterWithSessionAsync("password-revoke", email);
        using HttpResponseMessage secondLogin = await PostJsonAsync(
            "/api/auth/login",
            new { email, password = Password, offerVersion = OfferVersion, privacyPolicyVersion = PrivacyPolicyVersion });
        secondLogin.StatusCode.Should().Be(HttpStatusCode.OK);
        string secondToken = (await ReadJsonAsync(secondLogin)).GetProperty("accessToken").GetString()!;
        string secondCookie = GetRefreshCookie(secondLogin);

        // Act
        using HttpResponseMessage change = await PostJsonAsync(
            "/api/auth/change-password",
            new { currentPassword = Password, newPassword = "AnotherPass123!Ab" },
            secondToken);
        change.StatusCode.Should().Be(HttpStatusCode.NoContent);
        string clearedCookie = GetRefreshSetCookie(change);
        clearedCookie.Should().Contain("path=/api/auth");
        clearedCookie.Should().ContainEquivalentOf("expires=thu, 01 jan 1970");

        // Assert
        using HttpResponseMessage firstRefresh = await PostWithoutBodyAsync("/api/auth/refresh", firstCookie);
        firstRefresh.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using HttpResponseMessage secondRefresh = await PostWithoutBodyAsync("/api/auth/refresh", secondCookie);
        secondRefresh.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // The old access token is rejected because its session was revoked.
        using HttpResponseMessage sessions = await GetAsync("/api/me/sessions", firstToken);
        sessions.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task GetSessions_AccessTokenWithoutSessionId_IsRejected()
    {
        // Arrange
        (string accessToken, string _) = await RegisterWithSessionAsync("no-sid");
        JwtSecurityToken parsed = new JwtSecurityTokenHandler().ReadJwtToken(accessToken);
        Guid userId = Guid.Parse(parsed.Claims.Single(claim => claim.Type == JwtClaimNames.Subject).Value);

        using IServiceScope scope = _host.Services.CreateScope();
        IJwtTokenService jwtTokenService = scope.ServiceProvider.GetRequiredService<IJwtTokenService>();
        string tokenWithoutSession = jwtTokenService.GenerateToken(userId, null, null);

        // Act
        using HttpResponseMessage response = await GetAsync("/api/me/sessions", tokenWithoutSession);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Preflight_Refresh_AllowsConfiguredFrontendOriginWithCredentials()
    {
        // Act
        using HttpResponseMessage allowed = await SendPreflightAsync("/api/auth/refresh", "https://app.example.test");
        using HttpResponseMessage foreign = await SendPreflightAsync("/api/auth/refresh", "https://evil.example");

        // Assert
        allowed.Headers.GetValues("Access-Control-Allow-Origin")
            .Should().ContainSingle().Which.Should().Be("https://app.example.test");
        allowed.Headers.GetValues("Access-Control-Allow-Credentials")
            .Should().ContainSingle().Which.Should().Be("true");
        foreign.Headers.Contains("Access-Control-Allow-Origin").Should().BeFalse();
    }

    [Theory]
    [InlineData("/api/auth/login")]
    [InlineData("/api/auth/register")]
    [InlineData("/api/auth/logout")]
    [InlineData("/api/auth/change-password")]
    [InlineData("/api/auth/confirm-email")]
    [InlineData("/api/auth/confirm-email/resend")]
    [InlineData("/api/auth/forgot-password")]
    [InlineData("/api/auth/reset-password")]
    public async Task Preflight_CredentialedAuthEndpoint_AllowsOnlyConfiguredFrontendOrigin(string path)
    {
        // These endpoints are called by the frontend with withCredentials: true (refresh cookie).
        using HttpResponseMessage allowed = await SendPreflightAsync(path, "https://app.example.test");
        using HttpResponseMessage foreign = await SendPreflightAsync(path, "https://evil.example");

        allowed.Headers.GetValues("Access-Control-Allow-Origin")
            .Should().ContainSingle().Which.Should().Be("https://app.example.test");
        allowed.Headers.GetValues("Access-Control-Allow-Credentials")
            .Should().ContainSingle().Which.Should().Be("true");
        foreign.Headers.Contains("Access-Control-Allow-Origin").Should().BeFalse();
    }

    [Fact]
    public async Task Post_Refresh_ResponseBodyDoesNotContainRotatedRefreshToken()
    {
        // Arrange
        (string _, string cookie) = await RegisterWithSessionAsync("refresh-body-token");
        using HttpResponseMessage refresh = await PostWithoutBodyAsync("/api/auth/refresh", cookie);
        refresh.StatusCode.Should().Be(HttpStatusCode.OK);

        // Act
        string body = await refresh.Content.ReadAsStringAsync();
        string rotatedToken = GetRefreshCookie(refresh).Split('=', 2)[1];

        // Assert
        body.Should().NotContain(rotatedToken);
        body.Should().Contain("accessToken");
    }

    [Fact]
    public async Task Post_Refresh_WithInvalidCookie_ErrorBodyDoesNotEchoPresentedToken()
    {
        // Arrange
        const string presentedToken = "sensitive-refresh-token-value-123";
        using HttpResponseMessage response = await PostWithoutBodyAsync(
            "/api/auth/refresh",
            $"delobytes_refresh={presentedToken}");

        // Act
        string body = await response.Content.ReadAsStringAsync();

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        body.Should().Contain("identity.session.invalid");
        body.Should().NotContain(presentedToken);
    }

    [Fact]
    public void Observability_ExcludesRefreshCookieHeadersAndTokenBearingPathsFromHttpLogging()
    {
        // Arrange
        HttpContextLoggingOptions options = _host.Services
            .GetRequiredService<IOptions<HttpContextLoggingOptions>>().Value;

        // Assert
        options.SkipRequestHeaders.Should().Contain("Cookie");
        options.SkipResponseHeaders.Should().Contain("Set-Cookie");
        options.SkipPaths.Should().Contain(new PathString("/api/auth/login"));
        options.SkipPaths.Should().Contain(new PathString("/api/auth/register"));
        options.SkipPaths.Should().Contain(new PathString("/api/auth/refresh"));
        options.SkipPaths.Should().Contain(new PathString("/api/auth/logout"));
        options.SkipPaths.Should().Contain(new PathString("/api/auth/oauth/exchange"));
    }

    private static string UniqueEmail(string prefix)
    {
        return $"{prefix}-{Guid.NewGuid():N}@example.com";
    }

    private async Task<(string AccessToken, string Cookie)> RegisterWithSessionAsync(
        string prefix,
        string? emailOverride = null)
    {
        string email = emailOverride ?? UniqueEmail(prefix);

        using HttpResponseMessage register = await PostJsonAsync(
            "/api/auth/register",
            new { email, password = Password, offerVersion = OfferVersion, privacyPolicyVersion = PrivacyPolicyVersion });
        register.StatusCode.Should().Be(HttpStatusCode.Accepted);

        using HttpResponseMessage login = await PostJsonAsync(
            "/api/auth/login",
            new { email, password = Password, offerVersion = OfferVersion, privacyPolicyVersion = PrivacyPolicyVersion });
        login.StatusCode.Should().Be(HttpStatusCode.OK);

        JsonElement body = await ReadJsonAsync(login);
        string accessToken = body.GetProperty("accessToken").GetString()!;
        string cookie = GetRefreshCookie(login);

        return (accessToken, cookie);
    }

    private static string GetRefreshSetCookie(HttpResponseMessage response)
    {
        return response.Headers
            .GetValues("Set-Cookie")
            .Single(header => header.StartsWith(RefreshCookieName + "=", StringComparison.Ordinal));
    }

    private static string GetRefreshCookie(HttpResponseMessage response)
    {
        return GetRefreshSetCookie(response).Split(';', 2)[0];
    }

    private static Guid ReadSessionId(string accessToken)
    {
        JwtSecurityToken token = new JwtSecurityTokenHandler().ReadJwtToken(accessToken);
        string value = token.Claims.Single(claim => claim.Type == JwtClaimNames.SessionId).Value;
        return Guid.Parse(value);
    }

    private Task<HttpResponseMessage> PostJsonAsync(
        string path,
        object body,
        string? accessToken = null,
        string? cookie = null)
    {
        HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(body),
        };

        AddHeaders(request, accessToken, cookie);

        return _host.Client.SendAsync(request);
    }

    private Task<HttpResponseMessage> PostWithoutBodyAsync(
        string path,
        string? cookie = null,
        string? accessToken = null)
    {
        HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, path);
        AddHeaders(request, accessToken, cookie);
        return _host.Client.SendAsync(request);
    }

    private Task<HttpResponseMessage> GetAsync(string path, string accessToken)
    {
        HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, path);
        AddHeaders(request, accessToken, cookie: null);
        return _host.Client.SendAsync(request);
    }

    private Task<HttpResponseMessage> DeleteAsync(string path, string accessToken)
    {
        HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Delete, path);
        AddHeaders(request, accessToken, cookie: null);
        return _host.Client.SendAsync(request);
    }

    private Task<HttpResponseMessage> SendPreflightAsync(string path, string origin)
    {
        HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Options, path);
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "content-type");
        return _host.Client.SendAsync(request);
    }

    private static void AddHeaders(HttpRequestMessage request, string? accessToken, string? cookie)
    {
        if (accessToken is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }

        if (cookie is not null)
        {
            request.Headers.Add("Cookie", cookie);
        }
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        string json = await response.Content.ReadAsStringAsync();
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
