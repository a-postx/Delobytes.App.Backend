using System.Net;
using System.Net.Http.Json;
using FluentAssertions;

namespace Delobytes.App.Backend.Tests.Api;

/// <summary>
/// Verifies that the anonymous account-creating endpoints are throttled per client address
/// with the production defaults (register: 5 per minute, OAuth authorize and callback: 10 per minute).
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
                });

            allowed.StatusCode.Should().Be(
                HttpStatusCode.Created,
                "attempt {0} is within the register limit",
                attempt);
        }

        using HttpResponseMessage rejected = await PostJsonAsync(
            "/api/auth/register",
            new { email = $"limit-6-{Guid.NewGuid():N}@example.com", password = "Secret123!Ab" });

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
            using HttpResponseMessage allowed = await _host.Client.GetAsync("/api/auth/yandex/authorize");

            allowed.StatusCode.Should().Be(
                HttpStatusCode.Redirect,
                "attempt {0} is within the authorize limit",
                attempt);
        }

        using HttpResponseMessage rejected = await _host.Client.GetAsync("/api/auth/yandex/authorize");

        rejected.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    private Task<HttpResponseMessage> PostJsonAsync(string path, object body)
    {
        HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(body),
        };

        return _host.Client.SendAsync(request);
    }
}
