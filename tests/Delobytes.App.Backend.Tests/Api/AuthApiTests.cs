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
/// End-to-end authentication over the real HTTP pipeline: registration, password login,
/// tenant creation, the current-user projection, and OAuth callbacks with stubbed providers.
/// </summary>
public sealed class AuthApiTests : IClassFixture<AuthApiHost>
{
    private const string Password = "Secret123!Ab";
    private const string OfferVersion = "06.12.2026";
    private const string PrivacyPolicyVersion = "06.12.2026";
    private const string RefreshCookieName = "delobytes_refresh";
    private const string BindingCookieName = "delobytes_oauth_binding";

    private readonly AuthApiHost _host;

    public AuthApiTests(AuthApiHost host)
    {
        _host = host;
    }

    [Fact]
    public async Task Post_Register_NewAccount_Returns202WithoutSession()
    {
        using HttpResponseMessage response = await PostJsonAsync(
            "/api/auth/register",
            new
            {
                email = UniqueEmail("register"),
                password = Password,
                displayName = "Ivan",
                offerVersion = OfferVersion,
                privacyPolicyVersion = PrivacyPolicyVersion,
            });

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        response.Headers.TryGetValues("Set-Cookie", out _).Should().BeFalse();
        response.Headers.CacheControl.Should().NotBeNull();
        response.Headers.CacheControl!.NoStore.Should().BeTrue();

        JsonElement body = await ReadJsonAsync(response);
        body.GetProperty("accessToken").ValueKind.Should().Be(JsonValueKind.Null);
        body.GetProperty("userId").ValueKind.Should().Be(JsonValueKind.Null);
        body.GetProperty("requiresTenantSetup").GetBoolean().Should().BeFalse();
        body.GetProperty("success").GetBoolean().Should().BeTrue();
        body.GetProperty("emailConfirmationRequired").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task Post_Register_SecondTimeBeforeConfirmation_ReturnsSameResponse()
    {
        string email = UniqueEmail("duplicate");

        using HttpResponseMessage first = await PostJsonAsync(
            "/api/auth/register",
            new { email, password = Password, offerVersion = OfferVersion, privacyPolicyVersion = PrivacyPolicyVersion });
        first.StatusCode.Should().Be(HttpStatusCode.Accepted);

        using HttpResponseMessage second = await PostJsonAsync(
            "/api/auth/register",
            new { email, password = Password, offerVersion = OfferVersion, privacyPolicyVersion = PrivacyPolicyVersion });
        second.StatusCode.Should().Be(HttpStatusCode.Accepted);

        string firstBody = await first.Content.ReadAsStringAsync();
        string secondBody = await second.Content.ReadAsStringAsync();
        secondBody.Should().Be(firstBody);
    }

    [Fact]
    public async Task Post_Register_AfterConfirmation_ReturnsSameResponse()
    {
        string email = UniqueEmail("confirmed-duplicate");

        using HttpResponseMessage first = await PostJsonAsync(
            "/api/auth/register",
            new { email, password = Password, offerVersion = OfferVersion, privacyPolicyVersion = PrivacyPolicyVersion });
        first.StatusCode.Should().Be(HttpStatusCode.Accepted);

        await MarkEmailConfirmedAsync(email);

        using HttpResponseMessage second = await PostJsonAsync(
            "/api/auth/register",
            new { email, password = Password, offerVersion = OfferVersion, privacyPolicyVersion = PrivacyPolicyVersion });
        second.StatusCode.Should().Be(HttpStatusCode.Accepted);

        string firstBody = await first.Content.ReadAsStringAsync();
        string secondBody = await second.Content.ReadAsStringAsync();
        secondBody.Should().Be(firstBody);
    }

    [Fact]
    public async Task Post_Login_UnknownEmail_Returns401()
    {
        using HttpResponseMessage response = await PostJsonAsync(
            "/api/auth/login",
            new { email = UniqueEmail("missing"), password = Password });

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        JsonElement body = await ReadJsonAsync(response);
        body.GetProperty("code").GetString().Should().Be("common.unauthorized");
    }

    [Fact]
    public async Task Post_Login_WrongPassword_Returns401()
    {
        string email = UniqueEmail("wrong-password");
        await RegisterAsync(email);

        using HttpResponseMessage response = await PostJsonAsync(
            "/api/auth/login",
            new { email, password = "not-the-password" });

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Post_Login_ValidCredentials_ReturnsSession()
    {
        string email = UniqueEmail("login");
        await RegisterAsync(email);

        using HttpResponseMessage response = await PostJsonAsync(
            "/api/auth/login",
            new { email, password = Password, offerVersion = OfferVersion, privacyPolicyVersion = PrivacyPolicyVersion });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Headers.CacheControl.Should().NotBeNull();
        response.Headers.CacheControl!.NoStore.Should().BeTrue();

        JsonElement body = await ReadJsonAsync(response);
        body.GetProperty("accessToken").GetString().Should().NotBeNullOrWhiteSpace();
        body.GetProperty("requiresTenantSetup").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task Post_TenantCreate_KeepsCurrentTenantUntilExplicitSwitch()
    {
        string email = UniqueEmail("tenant-create-stay");
        string setupToken = await RegisterAsync(email);
        string firstTenantToken = await CreateTenantAsync(setupToken, "Current tenant");
        JsonElement initialMe = await GetMeAsync(firstTenantToken);
        Guid currentTenantId = initialMe.GetProperty("tenantId").GetGuid();

        using HttpResponseMessage create = await PostJsonAsync(
            "/api/tenant/create",
            new { tenantName = "Additional tenant" },
            firstTenantToken);
        create.StatusCode.Should().Be(HttpStatusCode.OK);

        JsonElement createdBody = await ReadJsonAsync(create);
        Guid newTenantId = createdBody.GetProperty("tenantId").GetGuid();
        newTenantId.Should().NotBe(currentTenantId);

        // The current access token still points at the current tenant.
        JsonElement meAfterCreate = await GetMeAsync(firstTenantToken);
        meAfterCreate.GetProperty("tenantId").GetGuid().Should().Be(currentTenantId);
        meAfterCreate.GetProperty("tenantName").GetString().Should().Be("Current tenant");

        // The new tenant is selected only by an explicit switch.
        using HttpResponseMessage switchResponse = await PostJsonAsync(
            "/api/tenant/switch",
            new { targetTenantId = newTenantId },
            firstTenantToken);
        switchResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        JsonElement switchBody = await ReadJsonAsync(switchResponse);
        string switchedToken = switchBody.GetProperty("accessToken").GetString()!;
        JsonElement meAfterSwitch = await GetMeAsync(switchedToken);
        meAfterSwitch.GetProperty("tenantId").GetGuid().Should().Be(newTenantId);
        meAfterSwitch.GetProperty("tenantName").GetString().Should().Be("Additional tenant");
    }

    [Fact]
    public async Task Post_TenantSwitch_RejectsAccessTokenMintedForPreviousTenant()
    {
        // Arrange: two tenants in one session, then switch to the second.
        string email = UniqueEmail("switch-old-token");
        string setupToken = await RegisterAsync(email);
        string firstTenantToken = await CreateTenantAsync(setupToken, "First tenant");

        using HttpResponseMessage create = await PostJsonAsync(
            "/api/tenant/create",
            new { tenantName = "Second tenant" },
            firstTenantToken);
        create.StatusCode.Should().Be(HttpStatusCode.OK);
        Guid secondTenantId = (await ReadJsonAsync(create)).GetProperty("tenantId").GetGuid();

        using HttpResponseMessage switchResponse = await PostJsonAsync(
            "/api/tenant/switch",
            new { targetTenantId = secondTenantId },
            firstTenantToken);
        switchResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        string switchedToken = (await ReadJsonAsync(switchResponse)).GetProperty("accessToken").GetString()!;

        // Act: the new token works, the previous tenant token of the same session does not.
        JsonElement me = await GetMeAsync(switchedToken);
        me.GetProperty("tenantId").GetGuid().Should().Be(secondTenantId);

        using HttpRequestMessage oldRequest = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        oldRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", firstTenantToken);
        using HttpResponseMessage oldResponse = await _host.Client.SendAsync(oldRequest);

        // Assert
        oldResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Post_Refresh_SetupSessionOnAnotherDevice_PicksUpDefaultTenant()
    {
        // Arrange: two sessions of a user without a tenant; a tenant is created from the first one.
        string email = UniqueEmail("refresh-promote");
        await RegisterAsync(email);

        using HttpResponseMessage loginA = await PostJsonAsync(
            "/api/auth/login",
            new { email, password = Password, offerVersion = OfferVersion, privacyPolicyVersion = PrivacyPolicyVersion });
        loginA.StatusCode.Should().Be(HttpStatusCode.OK);
        string deviceAToken = (await ReadJsonAsync(loginA)).GetProperty("accessToken").GetString()!;

        using HttpResponseMessage loginB = await PostJsonAsync(
            "/api/auth/login",
            new { email, password = Password, offerVersion = OfferVersion, privacyPolicyVersion = PrivacyPolicyVersion });
        loginB.StatusCode.Should().Be(HttpStatusCode.OK);
        string deviceBCookie = GetRefreshCookie(loginB);

        await CreateTenantAsync(deviceAToken, "Shared tenant");

        // Act: the second device refreshes its setup session.
        using HttpResponseMessage refresh = await PostWithoutBodyAsync("/api/auth/refresh", deviceBCookie);

        // Assert
        refresh.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonElement body = await ReadJsonAsync(refresh);
        body.GetProperty("requiresTenantSetup").GetBoolean().Should().BeFalse();
        body.GetProperty("tenantId").ValueKind.Should().NotBe(JsonValueKind.Null);

        string deviceBToken = body.GetProperty("accessToken").GetString()!;
        JsonElement me = await GetMeAsync(deviceBToken);
        me.GetProperty("tenantName").GetString().Should().Be("Shared tenant");
    }

    [Fact]
    public async Task Get_Me_ForLocalAccount_ReportsLocalProviderAndPasswordCapability()
    {
        string email = UniqueEmail("local-me");
        string setupToken = await RegisterAsync(email);
        string tenantToken = await CreateTenantAsync(setupToken, "Local account tenant");

        JsonElement me = await GetMeAsync(tenantToken);

        me.GetProperty("email").GetString().Should().Be(email);
        me.GetProperty("tenantName").GetString().Should().Be("Local account tenant");
        me.GetProperty("identityProvider").GetString().Should().Be("Local");
        me.GetProperty("canChangePassword").GetBoolean().Should().BeTrue();
        me.GetProperty("emailConfirmed").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task Get_Me_ForOAuthAccount_ReportsProviderAndNoPasswordCapability()
    {
        string setupToken = await OAuthLoginAsync("yandex");
        string tenantToken = await CreateTenantAsync(setupToken, "Yandex account tenant");

        JsonElement me = await GetMeAsync(tenantToken);

        me.GetProperty("identityProvider").GetString().Should().Be("YandexID");
        me.GetProperty("canChangePassword").GetBoolean().Should().BeFalse();

        // Yandex ID exposes no verification flag; the account is confirmed by product decision.
        me.GetProperty("emailConfirmed").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task Get_Me_AfterMembershipRemoved_Returns401()
    {
        string email = UniqueEmail("removed-member");
        string setupToken = await RegisterAsync(email);
        string tenantToken = await CreateTenantAsync(setupToken, "Removal tenant");
        JsonElement me = await GetMeAsync(tenantToken);
        Guid userId = me.GetProperty("userId").GetGuid();
        Guid tenantId = me.GetProperty("tenantId").GetGuid();

        using (IServiceScope scope = _host.Services.CreateScope())
        {
            IdentityDbContext db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            TenantMembership? membership = await db.TenantMemberships
                .FirstOrDefaultAsync(m => m.UserId == userId && m.TenantId == tenantId);

            membership.Should().NotBeNull();
            db.TenantMemberships.Remove(membership!);
            await db.SaveChangesAsync();
        }

        IUserAuthorizationCache cache = _host.Services.GetRequiredService<IUserAuthorizationCache>();
        cache.Invalidate(userId, tenantId);

        using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tenantToken);
        using HttpResponseMessage response = await _host.Client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task AdminOnlyEndpoint_AfterRoleDemoted_Returns403()
    {
        string email = UniqueEmail("demoted-role");
        string setupToken = await RegisterAsync(email);
        string tenantToken = await CreateTenantAsync(setupToken, "Demotion tenant");
        JsonElement me = await GetMeAsync(tenantToken);
        Guid userId = me.GetProperty("userId").GetGuid();
        Guid tenantId = me.GetProperty("tenantId").GetGuid();

        using (IServiceScope scope = _host.Services.CreateScope())
        {
            IdentityDbContext db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            TenantMembership? membership = await db.TenantMemberships
                .FirstOrDefaultAsync(m => m.UserId == userId && m.TenantId == tenantId);

            membership.Should().NotBeNull();
            membership!.Role = Role.Manager;
            await db.SaveChangesAsync();
        }

        IUserAuthorizationCache cache = _host.Services.GetRequiredService<IUserAuthorizationCache>();
        cache.Invalidate(userId, tenantId);

        using HttpResponseMessage response = await PostJsonAsync(
            "/api/integrations/jobs/products-import",
            new { connectionId = Guid.NewGuid() },
            tenantToken);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task OAuthLogin_Google_ReturnsSetupSession()
    {
        string setupToken = await OAuthLoginAsync("google");

        setupToken.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task Post_ChangePassword_ForOAuthAccount_Returns422()
    {
        string setupToken = await OAuthLoginAsync("yandex");

        using HttpResponseMessage response = await PostJsonAsync(
            "/api/auth/change-password",
            new { currentPassword = "whatever", newPassword = "AnotherPass123!" },
            setupToken);

        // The UI hides the section, but the server must refuse it independently.
        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        JsonElement body = await ReadJsonAsync(response);
        body.GetProperty("code").GetString().Should().Be("common.validation_failed");
    }

    [Theory]
    [InlineData("yandex", "Yandex")]
    [InlineData("google", "Google")]
    public async Task Get_OAuthAuthorize_RedirectsToProviderWithPkceStateAndBindingCookie(
        string provider,
        string providerLabel)
    {
        // Act
        using HttpResponseMessage response = await _host.Client.GetAsync(
            $"/api/auth/{provider}/authorize?offerVersion={OfferVersion}&privacyPolicyVersion={PrivacyPolicyVersion}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location.Should().NotBeNull();
        Uri location = response.Headers.Location!;
        location.ToString().Should().StartWith($"https://stub-{provider}.example/authorize?");

        Dictionary<string, string> query = QueryHelpers.ParseQuery(location.Query)
            .ToDictionary(pair => pair.Key, pair => pair.Value.ToString());
        query["response_type"].Should().Be("code");
        query["client_id"].Should().Be($"stub-{providerLabel}");
        query["redirect_uri"].Should().Be($"https://api.example.test/api/auth/{provider}/callback");
        query["state"].Should().HaveLength(43);
        query["code_challenge"].Should().HaveLength(43);
        query["code_challenge_method"].Should().Be("S256");

        string setCookie = response.Headers
            .GetValues("Set-Cookie")
            .Single(header => header.StartsWith(BindingCookieName + "=", StringComparison.Ordinal));
        setCookie.Should().ContainEquivalentOf("httponly");
        setCookie.Should().ContainEquivalentOf("samesite=lax");
        setCookie.Should().Contain("path=/api/auth");
        setCookie.Should().NotContain(query["state"]);
    }

    [Theory]
    [InlineData("yandex")]
    [InlineData("google")]
    public async Task OAuthCallback_ValidStateAndCookie_RedirectsWithOneTimeTicketAndExchangeReturnsSession(string provider)
    {
        // Arrange
        (string state, string bindingCookie) = await StartOAuthAsync(provider);

        // Act
        using HttpResponseMessage callback = await SendCallbackAsync(provider, "stub-code", state, bindingCookie);

        // Assert
        callback.StatusCode.Should().Be(HttpStatusCode.Redirect);
        callback.Headers.Location.Should().NotBeNull();
        Uri frontendLocation = callback.Headers.Location!;
        frontendLocation.ToString().Should().StartWith($"https://app.example.test/auth/{provider}/callback?");
        Dictionary<string, string> query = QueryHelpers.ParseQuery(frontendLocation.Query)
            .ToDictionary(pair => pair.Key, pair => pair.Value.ToString());
        query.Should().ContainKey("ticket");
        string ticket = query["ticket"];
        ticket.Should().HaveLength(43);
        query.Should().NotContainKey("code");
        query.Should().NotContainKey("accessToken");
        frontendLocation.ToString().Should().NotContain("eyJ");

        // The binding cookie stays in the browser until the ticket is exchanged.
        callback.Headers.Contains("Set-Cookie").Should().BeFalse();

        using HttpResponseMessage exchange = await PostJsonAsync(
            "/api/auth/oauth/exchange",
            new { ticket },
            cookie: bindingCookie);
        exchange.StatusCode.Should().Be(HttpStatusCode.OK);

        JsonElement body = await ReadJsonAsync(exchange);
        body.GetProperty("accessToken").GetString().Should().NotBeNullOrWhiteSpace();
        body.GetProperty("userId").GetGuid().Should().NotBeEmpty();

        // The ticket is single-use: a replay cannot mint a second session.
        using HttpResponseMessage replay = await PostJsonAsync(
            "/api/auth/oauth/exchange",
            new { ticket },
            cookie: bindingCookie);
        replay.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        JsonElement replayBody = await ReadJsonAsync(replay);
        replayBody.GetProperty("code").GetString().Should().Be("identity.oauth.ticket_invalid");
    }

    [Fact]
    public async Task OAuthExchange_MissingOrForeignBindingCookie_DoesNotConsumeTicket()
    {
        // Arrange
        (string state, string bindingCookie) = await StartOAuthAsync("google");
        using HttpResponseMessage callback = await SendCallbackAsync("google", "stub-code", state, bindingCookie);
        callback.StatusCode.Should().Be(HttpStatusCode.Redirect);
        string ticket = QueryHelpers.ParseQuery(callback.Headers.Location!.Query)["ticket"].ToString();
        ticket.Should().NotBeNullOrWhiteSpace();

        // Act: no cookie and a cookie from another browser must both fail.
        using HttpResponseMessage missingCookie = await PostJsonAsync("/api/auth/oauth/exchange", new { ticket });
        using HttpResponseMessage foreignCookie = await PostJsonAsync(
            "/api/auth/oauth/exchange",
            new { ticket },
            cookie: $"{BindingCookieName}=another-browser");

        // Assert
        missingCookie.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        foreignCookie.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // Neither failed attempt consumed the ticket, so the originating browser can still use it.
        using HttpResponseMessage exchange = await PostJsonAsync(
            "/api/auth/oauth/exchange",
            new { ticket },
            cookie: bindingCookie);
        exchange.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Preflight_OAuthExchange_AllowsConfiguredFrontendOriginWithCredentials()
    {
        // Arrange
        using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Options, "/api/auth/oauth/exchange");
        request.Headers.Add("Origin", "https://app.example.test");
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "content-type");

        // Act
        using HttpResponseMessage response = await _host.Client.SendAsync(request);

        // Assert
        response.Headers.GetValues("Access-Control-Allow-Origin")
            .Should().ContainSingle().Which.Should().Be("https://app.example.test");
        response.Headers.GetValues("Access-Control-Allow-Credentials")
            .Should().ContainSingle().Which.Should().Be("true");
    }

    [Fact]
    public async Task Preflight_OAuthExchange_ForeignOriginIsNotAllowed()
    {
        // Arrange
        using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Options, "/api/auth/oauth/exchange");
        request.Headers.Add("Origin", "https://evil.example");
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "content-type");

        // Act
        using HttpResponseMessage response = await _host.Client.SendAsync(request);

        // Assert
        response.Headers.Contains("Access-Control-Allow-Origin").Should().BeFalse();
    }

    [Fact]
    public void Observability_SkipsOAuthExchangeFromBodyLogging()
    {
        // The exchange request carries the ticket and the response carries the JWT.
        IOptions<HttpContextLoggingOptions> loggingOptions = _host.Services
            .GetRequiredService<IOptions<HttpContextLoggingOptions>>();

        loggingOptions.Value.SkipPaths.Should().Contain(new PathString("/api/auth/oauth/exchange"));
    }

    [Fact]
    public async Task OAuthCallback_ForgedState_RedirectsWithStateError()
    {
        // Arrange
        (_, string bindingCookie) = await StartOAuthAsync("yandex");

        // Act
        using HttpResponseMessage callback = await SendCallbackAsync("yandex", "stub-code", "forged-state", bindingCookie);

        // Assert
        callback.StatusCode.Should().Be(HttpStatusCode.Redirect);
        callback.Headers.Location!.ToString().Should().Be(
            "https://app.example.test/auth/yandex/callback?error=oauth_state_invalid");
    }

    [Fact]
    public async Task OAuthCallback_MissingBindingCookie_RedirectsWithStateError()
    {
        // Arrange
        (string state, _) = await StartOAuthAsync("google");

        // Act
        using HttpResponseMessage callback = await SendCallbackAsync("google", "stub-code", state, bindingCookie: null);

        // Assert
        callback.StatusCode.Should().Be(HttpStatusCode.Redirect);
        callback.Headers.Location!.ToString().Should().Be(
            "https://app.example.test/auth/google/callback?error=oauth_state_invalid");
    }

    [Fact]
    public async Task OAuthCallback_ReusedState_RedirectsWithStateError()
    {
        // Arrange
        (string state, string bindingCookie) = await StartOAuthAsync("google");
        using HttpResponseMessage first = await SendCallbackAsync("google", "stub-code", state, bindingCookie);
        first.StatusCode.Should().Be(HttpStatusCode.Redirect);
        first.Headers.Location!.ToString().Should().Contain("?ticket=");

        // Act
        using HttpResponseMessage second = await SendCallbackAsync("google", "stub-code", state, bindingCookie);

        // Assert
        second.StatusCode.Should().Be(HttpStatusCode.Redirect);
        second.Headers.Location!.ToString().Should().Be(
            "https://app.example.test/auth/google/callback?error=oauth_state_invalid");
    }

    [Fact]
    public async Task OAuthCallback_WrongBindingCookie_DoesNotBurnState()
    {
        // Arrange
        (string state, string bindingCookie) = await StartOAuthAsync("google");

        // Act: a callback from another browser must fail without consuming the state.
        using HttpResponseMessage wrong = await SendCallbackAsync(
            "google",
            "stub-code",
            state,
            $"{BindingCookieName}=another-browser");

        // Assert
        wrong.StatusCode.Should().Be(HttpStatusCode.Redirect);
        wrong.Headers.Location!.ToString().Should().Be(
            "https://app.example.test/auth/google/callback?error=oauth_state_invalid");

        // The original browser can still complete the login with the same state.
        using HttpResponseMessage valid = await SendCallbackAsync("google", "stub-code", state, bindingCookie);
        valid.StatusCode.Should().Be(HttpStatusCode.Redirect);
        string ticket = QueryHelpers.ParseQuery(valid.Headers.Location!.Query)["ticket"].ToString();
        ticket.Should().NotBeNullOrWhiteSpace();

        using HttpResponseMessage exchange = await PostJsonAsync(
            "/api/auth/oauth/exchange",
            new { ticket },
            cookie: bindingCookie);
        exchange.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task OAuthCallback_WrongProvider_DoesNotBurnState()
    {
        // Arrange
        (string state, string bindingCookie) = await StartOAuthAsync("google");

        // Act: a callback routed through the other provider must fail without consuming the state.
        using HttpResponseMessage wrong = await SendCallbackAsync("yandex", "stub-code", state, bindingCookie);

        // Assert
        wrong.StatusCode.Should().Be(HttpStatusCode.Redirect);
        wrong.Headers.Location!.ToString().Should().Be(
            "https://app.example.test/auth/yandex/callback?error=oauth_state_invalid");

        // The original provider callback still works with the same state.
        using HttpResponseMessage valid = await SendCallbackAsync("google", "stub-code", state, bindingCookie);
        valid.StatusCode.Should().Be(HttpStatusCode.Redirect);
        string ticket = QueryHelpers.ParseQuery(valid.Headers.Location!.Query)["ticket"].ToString();
        ticket.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task OAuthCallback_ProviderDenied_RedirectsWithDeniedError()
    {
        // Act
        using HttpResponseMessage response = await _host.Client.GetAsync("/api/auth/yandex/callback?error=access_denied");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location!.ToString().Should().Be(
            "https://app.example.test/auth/yandex/callback?error=oauth_denied");
    }

    [Fact]
    public async Task Post_LegacyOAuthCallback_IsNotAccepted()
    {
        // Act
        using HttpResponseMessage response = await PostJsonAsync(
            "/api/auth/yandex/callback",
            new { code = "stub-code", redirectUri = "https://app.example.test/auth/yandex/callback" });

        // Assert
        response.StatusCode.Should().BeOneOf(HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed);
    }

    [Fact]
    public async Task Post_OAuthExchange_UnknownTicket_Returns422WithIdentityCode()
    {
        // Act
        using HttpResponseMessage response = await PostJsonAsync(
            "/api/auth/oauth/exchange",
            new { ticket = "unknown-ticket" });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        JsonElement body = await ReadJsonAsync(response);
        body.GetProperty("code").GetString().Should().Be("identity.oauth.ticket_invalid");
    }

    private static string UniqueEmail(string prefix)
    {
        return $"{prefix}-{Guid.NewGuid():N}@example.com";
    }

    private async Task<string> RegisterAsync(string email)
    {
        using HttpResponseMessage register = await PostJsonAsync(
            "/api/auth/register",
            new { email, password = Password, offerVersion = OfferVersion, privacyPolicyVersion = PrivacyPolicyVersion });
        register.StatusCode.Should().Be(HttpStatusCode.Accepted);

        using HttpResponseMessage login = await PostJsonAsync(
            "/api/auth/login",
            new { email, password = Password, offerVersion = OfferVersion, privacyPolicyVersion = PrivacyPolicyVersion });
        login.StatusCode.Should().Be(HttpStatusCode.OK);

        JsonElement body = await ReadJsonAsync(login);
        return body.GetProperty("accessToken").GetString()!;
    }

    /// <summary>
    /// Simulates the user opening the confirmation link: the raw token only exists inside the
    /// email, so the test flips the flag directly.
    /// </summary>
    private async Task MarkEmailConfirmedAsync(string email)
    {
        using IServiceScope scope = _host.Services.CreateScope();
        IdentityDbContext db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();

        User? user = await db.Users.FirstOrDefaultAsync(u => u.Email == email);
        user.Should().NotBeNull();

        user!.EmailConfirmed = true;
        user.EmailConfirmedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
    }

    private async Task<(string State, string BindingCookie)> StartOAuthAsync(string provider)
    {
        using HttpResponseMessage response = await _host.Client.GetAsync(
            $"/api/auth/{provider}/authorize?offerVersion={OfferVersion}&privacyPolicyVersion={PrivacyPolicyVersion}");
        response.StatusCode.Should().Be(HttpStatusCode.Redirect);

        string state = QueryHelpers.ParseQuery(response.Headers.Location!.Query)["state"].ToString();
        state.Should().NotBeNullOrWhiteSpace();

        string setCookie = response.Headers
            .GetValues("Set-Cookie")
            .Single(header => header.StartsWith(BindingCookieName + "=", StringComparison.Ordinal));
        string bindingCookie = setCookie.Split(';', 2)[0];

        return (state, bindingCookie);
    }

    private async Task<HttpResponseMessage> SendCallbackAsync(
        string provider,
        string code,
        string state,
        string? bindingCookie)
    {
        string query = $"code={Uri.EscapeDataString(code)}&state={Uri.EscapeDataString(state)}";
        using HttpRequestMessage request = new HttpRequestMessage(
            HttpMethod.Get,
            $"/api/auth/{provider}/callback?{query}");

        if (bindingCookie is not null)
        {
            request.Headers.Add("Cookie", bindingCookie);
        }

        return await _host.Client.SendAsync(request);
    }

    private async Task<string> OAuthLoginAsync(string provider)
    {
        (string state, string bindingCookie) = await StartOAuthAsync(provider);

        using HttpResponseMessage callback = await SendCallbackAsync(provider, "stub-code", state, bindingCookie);
        callback.StatusCode.Should().Be(HttpStatusCode.Redirect);

        string ticket = QueryHelpers.ParseQuery(callback.Headers.Location!.Query)["ticket"].ToString();
        ticket.Should().NotBeNullOrWhiteSpace();

        using HttpResponseMessage exchange = await PostJsonAsync(
            "/api/auth/oauth/exchange",
            new { ticket },
            cookie: bindingCookie);
        exchange.StatusCode.Should().Be(HttpStatusCode.OK);

        JsonElement body = await ReadJsonAsync(exchange);
        return body.GetProperty("accessToken").GetString()!;
    }

    private async Task<string> CreateTenantAsync(string accessToken, string tenantName)
    {
        using HttpResponseMessage response = await PostJsonAsync(
            "/api/auth/create-tenant",
            new { tenantName },
            accessToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);

        JsonElement body = await ReadJsonAsync(response);
        string token = body.GetProperty("accessToken").GetString()!;
        token.Should().NotBeNullOrWhiteSpace();
        return token;
    }

    private async Task<JsonElement> GetMeAsync(string accessToken)
    {
        using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using HttpResponseMessage response = await _host.Client.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        return await ReadJsonAsync(response);
    }

    private static string GetRefreshCookie(HttpResponseMessage response)
    {
        string setCookie = response.Headers
            .GetValues("Set-Cookie")
            .Single(header => header.StartsWith(RefreshCookieName + "=", StringComparison.Ordinal));

        return setCookie.Split(';', 2)[0];
    }

    private Task<HttpResponseMessage> PostWithoutBodyAsync(string path, string? cookie = null)
    {
        HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, path);

        if (cookie is not null)
        {
            request.Headers.Add("Cookie", cookie);
        }

        return _host.Client.SendAsync(request);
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

        if (accessToken is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }

        if (cookie is not null)
        {
            request.Headers.Add("Cookie", cookie);
        }

        return _host.Client.SendAsync(request);
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        string json = await response.Content.ReadAsStringAsync();
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
