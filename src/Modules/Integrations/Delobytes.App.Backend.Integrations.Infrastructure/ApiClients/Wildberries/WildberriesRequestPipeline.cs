using System.Net;
using System.Text;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Application.Models;
using Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.RateLimiting;
using Microsoft.Extensions.Logging;

namespace Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.Wildberries;

/// <summary>
/// The single implementation of a Wildberries HTTP call: limiter admission, request, rate-limit
/// feedback and status classification. Callers own the URL, the body and what the answer means;
/// the transport, the retry pacing and the limiter bookkeeping live here.
/// </summary>
/// <remarks>
/// No logging of outcomes happens here on purpose. These messages name the specific endpoint
/// ("cards", "orders", "finance report", "seller-info") and some of them carry a connection or a
/// key fingerprint, so the caller — which knows which of them applies — writes them. The pacer's
/// own debug line is the only one this class emits.
/// </remarks>
internal sealed class WildberriesRequestPipeline
{
    private const int ResponseBodyLogLimit = 500;

    private readonly HttpClient _httpClient;
    private readonly IChannelRateLimiter _rateLimiter;
    private readonly RateLimitRequestPacer _pacer;

    public WildberriesRequestPipeline(
        HttpClient httpClient,
        IChannelRateLimiter rateLimiter,
        ILogger logger,
        TimeProvider timeProvider)
    {
        _httpClient = httpClient;
        _rateLimiter = rateLimiter;
        _pacer = new RateLimitRequestPacer(rateLimiter, timeProvider, logger);
    }

    /// <summary>
    /// Reserves a slot, issues one request and classifies the answer.
    /// </summary>
    /// <remarks>
    /// A limiter refusal and a <c>429</c> both return without throwing, because the caller has to
    /// keep its cursor and retry later. A non-success status other than <c>429</c> is also returned:
    /// what it means (a credential problem, a failed run, an empty page) differs per capability.
    /// A body that fails to deserialize surfaces as <see cref="System.Text.Json.JsonException"/> from
    /// <paramref name="readBody"/>, which is what lets the cards import retry a malformed payload.
    /// </remarks>
    /// <typeparam name="T">Shape the response body is read into.</typeparam>
    public async Task<WildberriesSendResult<T>> SendAsync<T>(
        WildberriesRequest request,
        Func<string, T?> readBody,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(readBody);

        if (request.SlotWaitTolerance is { } tolerance)
        {
            RateLimitAcquireResult? refusedSlot = await _pacer.WaitForSlotAsync(
                request.Scope, tolerance, cancellationToken);

            if (refusedSlot is not null)
            {
                return WildberriesSendResult<T>.Refused(refusedSlot.NextRequestAllowedAt);
            }
        }
        else
        {
            RateLimitAcquireResult acquireResult = await _rateLimiter.TryAcquireAsync(
                request.Scope, cancellationToken);

            if (!acquireResult.Acquired)
            {
                return WildberriesSendResult<T>.Refused(acquireResult.NextRequestAllowedAt);
            }
        }

        using HttpRequestMessage httpRequest = BuildRequest(request);

        using HttpResponseMessage response = await _httpClient.SendAsync(httpRequest, cancellationToken);

        RateLimitSignal rateLimitSignal = WildberriesRateLimitHeaders.Parse(response);

        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            DateTimeOffset retryAt = await _rateLimiter.ReportRateLimitedAsync(
                request.Scope, rateLimitSignal, cancellationToken);

            string throttledBody = await response.Content.ReadAsStringAsync(cancellationToken);

            return WildberriesSendResult<T>.RateLimited(
                rateLimitSignal, retryAt, TruncateForLog(throttledBody));
        }

        if (!response.IsSuccessStatusCode)
        {
            string errorBody = await response.Content.ReadAsStringAsync(cancellationToken);

            return WildberriesSendResult<T>.Failed(
                response.StatusCode, rateLimitSignal, TruncateForLog(errorBody));
        }

        // Reported before the body is read: the counters describe this response, and a body that
        // fails to deserialize must not cost the limiter its only feedback on the real allowance.
        // A 5xx never reaches here, so an outage cannot teach the pacing the wrong allowance.
        await _rateLimiter.ReportSuccessAsync(request.Scope, rateLimitSignal, cancellationToken);

        // 204 carries no body: the finance report uses it as the "no more rows" marker, and asking
        // the reader to deserialize an empty string would turn a normal end of data into a failure.
        if (response.StatusCode == HttpStatusCode.NoContent)
        {
            return WildberriesSendResult<T>.Ok(response.StatusCode, rateLimitSignal, default);
        }

        string body = await response.Content.ReadAsStringAsync(cancellationToken);

        return WildberriesSendResult<T>.Ok(response.StatusCode, rateLimitSignal, readBody(body));
    }

    private static HttpRequestMessage BuildRequest(WildberriesRequest request)
    {
        HttpRequestMessage httpRequest = new HttpRequestMessage(request.Method, request.Url);

        if (request.Body is not null)
        {
            httpRequest.Content = new StringContent(request.Body, Encoding.UTF8, "application/json");
        }

        // Explicit header takes precedence over WildberriesAuthHandler's own Connection resolution:
        // the key being validated may not belong to any persisted Connection yet.
        if (request.AuthorizationHeader is not null)
        {
            httpRequest.Headers.TryAddWithoutValidation("Authorization", request.AuthorizationHeader);
        }

        if (request.ConnectionId is { } connectionId)
        {
            httpRequest.Options.Set(WildberriesAuthHandler.ConnectionIdOptionKey, connectionId);
        }

        return httpRequest;
    }

    private static string? TruncateForLog(string responseBody)
    {
        if (string.IsNullOrEmpty(responseBody) || responseBody.Length <= ResponseBodyLogLimit)
        {
            return responseBody;
        }

        return responseBody[..ResponseBodyLogLimit];
    }
}
