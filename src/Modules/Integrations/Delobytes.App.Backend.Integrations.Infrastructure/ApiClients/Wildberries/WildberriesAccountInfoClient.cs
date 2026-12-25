using System.Text.Json.Serialization;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Application.Models;
using Delobytes.App.Backend.Integrations.Domain.Enums;
using Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.RateLimiting;
using Microsoft.Extensions.Logging;

namespace Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.Wildberries;

/// <summary>
/// Reads the seller identity Wildberries reports for a raw API key. The call authenticates with the
/// explicit header built here, so the limiter is paced on the key being checked rather than on a
/// persisted connection.
/// </summary>
internal sealed class WildberriesAccountInfoClient
{
    private readonly WildberriesRequestPipeline _pipeline;
    private readonly WildberriesContext _context;
    private readonly ILogger _logger;

    public WildberriesAccountInfoClient(
        WildberriesRequestPipeline pipeline,
        WildberriesContext context,
        ILogger logger)
    {
        _pipeline = pipeline;
        _context = context;
        _logger = logger;
    }

    /// <inheritdoc cref="IChannelApiClient.GetAccountInfoAsync"/>
    public async Task<AccountInfo?> GetAccountInfoAsync(
        Guid? connectionId,
        string apiKey,
        string? apiSecret,
        Dictionary<string, string>? settings,
        CancellationToken ct)
    {
        string baseUrl = await _context.GetEndpointUrlAsync(ChannelEndpointType.Common, ct);

        // The explicit header below is what the request actually authenticates with, so it is also
        // what the limiter must pace on: resolving the persisted Connection here would pace a
        // different key whenever the caller validates a candidate key that is not stored yet.
        RateLimitScope scope = new RateLimitScope(
            _context.RequireChannelCode(),
            apiKey,
            WildberriesApiMethodRegistry.SellerInfo);

        WildberriesRequest request = new WildberriesRequest(
            $"{baseUrl}/api/v1/seller-info",
            HttpMethod.Get,
            scope,
            Body: null,
            SlotWaitTolerance: null,
            ConnectionId: connectionId,
            AuthorizationHeader: $"Bearer {apiKey}");

        try
        {
            WildberriesSendResult<WildberriesSellerInfoResponse> result =
                await _pipeline.SendAsync<WildberriesSellerInfoResponse>(request, ct);

            if (result.SlotRefused)
            {
                // Account info is optional context, so a deferred call reports "unknown" rather than
                // burning a request the shared key budget has not released.
                _logger.LogInformation(
                    "Wildberries seller-info request was not issued: the rate limiter has not released " +
                    "the next slot for method {Method} until {NextAllowed:O}.",
                    scope.Method,
                    result.RetryAt);

                return null;
            }

            if (result.Throttled)
            {
                _logger.LogWarning(
                    "Wildberries seller-info was throttled (429, x-request-id {RequestId}); " +
                    "the next attempt is not due before {NextAttempt:O}.",
                    result.Signal.RequestId,
                    result.RetryAt);

                return null;
            }

            if (!result.IsSuccess)
            {
                _logger.LogWarning(
                    "Wildberries seller-info returned {StatusCode} (x-request-id {RequestId}).",
                    (int)result.StatusCode,
                    result.Signal.RequestId);

                return null;
            }

            if (result.Body is null)
            {
                return null;
            }

            return new AccountInfo
            {
                CustomerName = result.Body.Trademark,
                LegalName = result.Body.Name,
                Inn = result.Body.Tin,
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _logger.LogWarning(ex, "Failed to retrieve Wildberries seller info.");
            return null;
        }
    }

    private sealed class WildberriesSellerInfoResponse
    {
        [JsonPropertyName("name")]
        public string? Name { get; init; }

        [JsonPropertyName("tin")]
        public string? Tin { get; init; }

        [JsonPropertyName("trademark")]
        public string? Trademark { get; init; }
    }
}
