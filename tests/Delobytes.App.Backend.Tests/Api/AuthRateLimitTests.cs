using System.Net;
using System.Net.Http.Json;
using FluentAssertions;

namespace Delobytes.App.Backend.Tests.Api;

/// <summary>
/// Verifies that the authentication endpoints are throttled per client address with the
/// production defaults (register: 5 per minute, OAuth authorize, callback and exchange: 10 per
/// minute, refresh and logout: 30 per minute, change-password: 10 per minute) and that the
/// client address is taken from trusted proxy headers.
/// </summary>
public sealed class AuthRateLimitTests : IClassFixture<RateLimitAuthApiHost>
{
    private readonly RateLimitAuthApiHost _host;

    public AuthRateLimitTests(RateLimitAuthApiHost host)
    {
        _host = host;
    }

    [Fact]
    public async Task Post_Register_AbovePerMinuteLimit_Returns429()
    {
        // Register is limited to 5 requests per minute; the sixth must be rejected.
        for (int attempt = 1; attempt <= 5; attempt++)
        {
            using HttpResponseMessage allowed = await PostJsonAsync(
                "/api/auth/register",
                new
                {
                    email = $"limit-{attempt}-{Guid.NewGuid():N}@example.com",
                    password = "Secret123!Ab",
                    offerVersion = "06.12.2026",
                    privacyPolicyVersion = "06.12.2026",
                });

            allowed.StatusCode.Should().Be(
                HttpStatusCode.Accepted,
                "attempt {0} is within the register limit",
                attempt);
        }

        using HttpResponseMessage rejected = await PostJsonAsync(
            "/api/auth/register",
            new
            {
                email = $"limit-6-{Guid.NewGuid():N}@example.com",
                password = "Secret123!Ab",
                offerVersion = "06.12.2026",
                privacyPolicyVersion = "06.12.2026",
            });

        rejected.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task Get_OAuthCallback_AbovePerMinuteLimit_Returns429()
    {
        // Both callback routes share one policy limited to 10 requests per minute. Requests without
        // code/state/cookie are redirected to the frontend error view, but still consume the bucket.
        for (int attempt = 1; attempt <= 10; attempt++)
        {
            string path = attempt % 2 == 0
                ? "/api/auth/google/callback"
                : "/api/auth/yandex/callback";

            using HttpResponseMessage allowed = await _host.Client.GetAsync(path);

            allowed.StatusCode.Should().Be(
                HttpStatusCode.Redirect,
                "attempt {0} is within the callback limit",
                attempt);
        }

        using HttpResponseMessage rejected = await _host.Client.GetAsync("/api/auth/yandex/callback");

        rejected.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task Get_OAuthAuthorize_AbovePerMinuteLimit_Returns429()
    {
        // Starting a login is limited to 10 requests per minute.
        for (int attempt = 1; attempt <= 10; attempt++)
        {
            using HttpResponseMessage allowed = await _host.Client.GetAsync(
                "/api/auth/yandex/authorize?offerVersion=06.12.2026&privacyPolicyVersion=06.12.2026");

            allowed.StatusCode.Should().Be(
                HttpStatusCode.Redirect,
                "attempt {0} is within the authorize limit",
                attempt);
        }

        using HttpResponseMessage rejected = await _host.Client.GetAsync(
            "/api/auth/yandex/authorize?offerVersion=06.12.2026&privacyPolicyVersion=06.12.2026");

        rejected.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task Post_OAuthExchange_AbovePerMinuteLimit_Returns429()
    {
        using HttpClient client = CreateForwardedClient("10.0.0.11", "203.0.113.11");

        // A malformed ticket is rejected by the handler (422), but each attempt still consumes the
        // exchange bucket, which is limited to 10 requests per minute.
        for (int attempt = 1; attempt <= 10; attempt++)
        {
            using HttpResponseMessage allowed = await PostJsonAsync(
                client,
                "/api/auth/oauth/exchange",
                new { ticket = "invalid-ticket" });

            allowed.StatusCode.Should().Be(
                HttpStatusCode.UnprocessableEntity,
                "attempt {0} is within the exchange limit",
                attempt);
        }

        using HttpResponseMessage rejected = await PostJsonAsync(
            client,
            "/api/auth/oauth/exchange",
            new { ticket = "invalid-ticket" });

        rejected.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task Post_OAuthExchange_DoesNotShareBucketWithOAuthCallback()
    {
        using HttpClient client = CreateForwardedClient("10.0.0.12", "203.0.113.12");

        for (int attempt = 1; attempt <= 10; attempt++)
        {
            using HttpResponseMessage allowed = await client.GetAsync("/api/auth/yandex/callback");
            allowed.StatusCode.Should().Be(HttpStatusCode.Redirect);
        }

        using HttpResponseMessage throttledCallback = await client.GetAsync("/api/auth/yandex/callback");
        throttledCallback.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);

        using HttpResponseMessage exchange = await PostJsonAsync(
            client,
            "/api/auth/oauth/exchange",
            new { ticket = "invalid-ticket" });

        exchange.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task Post_Refresh_AbovePerMinuteLimit_Returns429()
    {
        using HttpClient client = CreateForwardedClient("10.0.0.21", "203.0.113.21");

        // A missing refresh cookie is rejected with 401, but each request still consumes the
        // refresh bucket, which is limited to 30 requests per minute.
        for (int attempt = 1; attempt <= 30; attempt++)
        {
            using HttpResponseMessage allowed = await PostWithoutBodyAsync(client, "/api/auth/refresh");

            allowed.StatusCode.Should().Be(
                HttpStatusCode.Unauthorized,
                "attempt {0} is within the refresh limit",
                attempt);
        }

        using HttpResponseMessage rejected = await PostWithoutBodyAsync(client, "/api/auth/refresh");

        rejected.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task Post_Logout_AbovePerMinuteLimit_Returns429()
    {
        using HttpClient client = CreateForwardedClient("10.0.0.22", "203.0.113.22");

        // Logout without any session identifiers is a 204 no-op, but it still consumes the
        // logout bucket, which is limited to 30 requests per minute.
        for (int attempt = 1; attempt <= 30; attempt++)
        {
            using HttpResponseMessage allowed = await PostWithoutBodyAsync(client, "/api/auth/logout");

            allowed.StatusCode.Should().Be(
                HttpStatusCode.NoContent,
                "attempt {0} is within the logout limit",
                attempt);
        }

        using HttpResponseMessage rejected = await PostWithoutBodyAsync(client, "/api/auth/logout");

        rejected.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task Post_ChangePassword_AbovePerMinuteLimit_Returns429()
    {
        using HttpClient client = CreateForwardedClient("10.0.0.23", "203.0.113.23");

        // An unauthenticated request is rejected with 401 before the handler runs, but each
        // attempt still consumes the change-password bucket, limited to 10 requests per minute.
        for (int attempt = 1; attempt <= 10; attempt++)
        {
            using HttpResponseMessage allowed = await PostJsonAsync(
                client,
                "/api/auth/change-password",
                new { currentPassword = "old-password", newPassword = "NewPassword123!Ab" });

            allowed.StatusCode.Should().Be(
                HttpStatusCode.Unauthorized,
                "attempt {0} is within the change-password limit",
                attempt);
        }

        using HttpResponseMessage rejected = await PostJsonAsync(
            client,
            "/api/auth/change-password",
            new { currentPassword = "old-password", newPassword = "NewPassword123!Ab" });

        rejected.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task Get_OAuthAuthorize_SeparatesClientsByTrustedForwardedAddress()
    {
        using HttpClient firstClient = CreateForwardedClient("10.0.0.13", "203.0.113.13");
        using HttpClient secondClient = CreateForwardedClient("10.0.0.13", "203.0.113.14");

        const string authorizePath =
            "/api/auth/yandex/authorize?offerVersion=06.12.2026&privacyPolicyVersion=06.12.2026";

        for (int attempt = 1; attempt <= 10; attempt++)
        {
            using HttpResponseMessage allowed = await firstClient.GetAsync(authorizePath);
            allowed.StatusCode.Should().Be(HttpStatusCode.Redirect);
        }

        using HttpResponseMessage rejected = await firstClient.GetAsync(authorizePath);
        rejected.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);

        using HttpResponseMessage secondClientResponse = await secondClient.GetAsync(authorizePath);
        secondClientResponse.StatusCode.Should().Be(
            HttpStatusCode.Redirect,
            "a different forwarded client behind the same trusted proxy has its own bucket");
    }

    [Fact]
    public async Task Get_OAuthAuthorize_FromUntrustedProxy_IgnoresForwardedClientAddress()
    {
        System.Net.IPAddress proxyAddress = System.Net.IPAddress.Parse("198.51.100.15");

        using HttpClient firstClient = _host.CreateClient(context =>
        {
            context.Connection.RemoteIpAddress = proxyAddress;
            context.Request.Headers["X-Forwarded-For"] = "203.0.113.15";
        });

        const string authorizePath =
            "/api/auth/yandex/authorize?offerVersion=06.12.2026&privacyPolicyVersion=06.12.2026";

        for (int attempt = 1; attempt <= 10; attempt++)
        {
            using HttpResponseMessage allowed = await firstClient.GetAsync(authorizePath);
            allowed.StatusCode.Should().Be(HttpStatusCode.Redirect);
        }

        using HttpClient secondClient = _host.CreateClient(context =>
        {
            context.Connection.RemoteIpAddress = proxyAddress;
            context.Request.Headers["X-Forwarded-For"] = "203.0.113.16";
        });

        using HttpResponseMessage rejected = await secondClient.GetAsync(authorizePath);
        rejected.StatusCode.Should().Be(
            HttpStatusCode.TooManyRequests,
            "forwarded headers from an untrusted address must not split the limiter bucket");
    }

    private HttpClient CreateForwardedClient(string proxyAddress, string clientAddress)
    {
        return _host.CreateClient(context =>
        {
            context.Connection.RemoteIpAddress = IPAddress.Parse(proxyAddress);
            context.Request.Headers["X-Forwarded-For"] = clientAddress;
            context.Request.Headers["X-Forwarded-Proto"] = "https";
        });
    }

    private Task<HttpResponseMessage> PostJsonAsync(string path, object body)
    {
        return PostJsonAsync(_host.Client, path, body);
    }

    private static Task<HttpResponseMessage> PostJsonAsync(HttpClient client, string path, object body)
    {
        HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(body),
        };

        return client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> PostWithoutBodyAsync(HttpClient client, string path)
    {
        HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, path);

        return client.SendAsync(request);
    }
}
