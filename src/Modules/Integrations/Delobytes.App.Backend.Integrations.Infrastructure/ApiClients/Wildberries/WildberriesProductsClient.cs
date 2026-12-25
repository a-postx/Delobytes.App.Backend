using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Delobytes.App.Backend.Contracts.Catalog;
using Delobytes.App.Backend.Integrations.Application.DTOs;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Application.Models;
using Delobytes.App.Backend.Integrations.Application.Options;
using Delobytes.App.Backend.Integrations.Application.SalesChannels;
using Delobytes.App.Backend.Integrations.Contracts.Models;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Domain.Enums;
using Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.RateLimiting;
using Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.Wildberries.Dtos;
using Microsoft.Extensions.Logging;

namespace Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.Wildberries;

/// <summary>
/// Wildberries product cards and their trash state pass. Both endpoints share the content base URL,
/// the card/trash request shape and the deserialization retry policy.
/// </summary>
internal sealed class WildberriesProductsClient : IProductsSource, IProductStateSource
{
    private const int DeserializationMaxAttempts = 3;

    private static readonly TimeSpan DefaultDeserializationRetryDelay = TimeSpan.FromMilliseconds(500);

    private readonly WildberriesRequestPipeline _pipeline;
    private readonly WildberriesContext _context;
    private readonly IConnectionResolver _connectionResolver;
    private readonly WildberriesImportOptions _options;
    private readonly ILogger _logger;
    private readonly TimeProvider _timeProvider;

    public WildberriesProductsClient(
        WildberriesRequestPipeline pipeline,
        WildberriesContext context,
        IConnectionResolver connectionResolver,
        WildberriesImportOptions options,
        ILogger logger,
        TimeProvider timeProvider)
    {
        _pipeline = pipeline;
        _context = context;
        _connectionResolver = connectionResolver;
        _options = options;
        _logger = logger;
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Base delay before retrying a response body that failed to deserialize. Exposed as a settable
    /// property so tests shorten it to keep retry assertions fast.
    /// </summary>
    internal TimeSpan DeserializationRetryDelay { get; set; } = DefaultDeserializationRetryDelay;

    /// <inheritdoc/>
    public IReadOnlyList<ProductStateScope> StateScopes { get; } = new[]
    {
        ProductStateScope.Trashed,
    };

    /// <inheritdoc cref="IProductsSource.GetProductCardsAsync"/>
    ///
    /// <remarks>
    /// Thin adapter over the cursor/limit overload below: the capability interface carries no
    /// success/failure flag of its own, so a non-success <see cref="ApiResponse{T}"/> is raised
    /// as an exception instead of being returned silently.
    /// </remarks>
    public async Task<ProductCardsPage> GetProductCardsAsync(
        Guid connectionId, ProductCardsPageRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        ApiResponse<ProductCardsData> response =
            await GetProductCardsAsync(connectionId, request.Cursor, request.Limit, cancellationToken);

        if (!response.IsSuccess)
        {
            throw new InvalidOperationException(
                $"Failed to retrieve Wildberries product cards: {response.ErrorMessage}");
        }

        return new ProductCardsPage
        {
            Cards = response.Data?.Cards.ToList() ?? new List<ChannelProductCard>(),
            NextCursor = response.Data?.NextCursor,
            TotalCount = response.Data?.TotalCount ?? 0
        };
    }

    /// <inheritdoc cref="IChannelApiClient.GetProductCardsAsync"/>
    public async Task<ApiResponse<ProductCardsData>> GetProductCardsAsync(
        Guid connectionId,
        ProductCardsCursor? cursor,
        int limit,
        CancellationToken ct)
    {
        _context.RequireTemplateId();

        if (limit < 1 || limit > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(limit), "Limit must be between 1 and 100.");
        }

        string baseUrl = await _context.GetEndpointUrlAsync(ChannelEndpointType.Content, ct);

        string requestJson = BuildCardsRequestJson(cursor, limit);

        Connection connection = await _connectionResolver.ResolveByIdAsync(connectionId, ct);

        RateLimitScope scope = new RateLimitScope(
            _context.RequireChannelCode(),
            connection.ApiKey,
            WildberriesApiMethodRegistry.ContentCardsList);

        // The products import has no continuation of its own: it walks a cursor page by page
        // inside a single run, so a refusal it cannot wait out ends the run. Waiting here is
        // what keeps a multi-page import alive under the same adaptive budget the orders
        // path respects.
        TimeSpan tolerance = TimeSpan.FromSeconds(Math.Max(0, _options.MaxInProcessWaitSeconds));

        WildberriesRequest request = new WildberriesRequest(
            $"{baseUrl}/content/v2/get/cards/list",
            HttpMethod.Post,
            scope,
            requestJson,
            tolerance,
            connectionId,
            AuthorizationHeader: null);

        try
        {
            WildberriesSendResult<WildberriesGetCardsResponse> result =
                await SendWithDeserializationRetryAsync<WildberriesGetCardsResponse>(request, "cards", ct);

            return ToCardsResponse(result);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "HTTP request failed when retrieving Wildberries product cards.");

            return CreateCardsFailure(null, $"Network error: {ex.Message}");
        }
        catch (TaskCanceledException ex)
        {
            _logger.LogWarning(ex, "Request timeout when retrieving Wildberries product cards.");

            return CreateCardsFailure(null, "Request timeout.");
        }
        catch (JsonException ex)
        {
            _logger.LogError(ex, "Failed to parse Wildberries cards API response.");

            return CreateCardsFailure(null, "Invalid JSON response from API.");
        }
    }

    /// <inheritdoc/>
    public async Task<ApiResponse<ProductStatesData>> GetProductStatesAsync(
        Guid connectionId,
        ProductStateScope scope,
        ProductCardsCursor? cursor,
        int limit,
        CancellationToken ct)
    {
        if (scope != ProductStateScope.Trashed)
        {
            throw new ArgumentOutOfRangeException(nameof(scope), scope, "Wildberries exposes only the trash state scope.");
        }

        _context.RequireTemplateId();

        if (limit < 1 || limit > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(limit), "Limit must be between 1 and 100.");
        }

        string baseUrl = await _context.GetEndpointUrlAsync(ChannelEndpointType.Content, ct);

        string requestJson = BuildTrashRequestJson(cursor, limit);

        Connection connection = await _connectionResolver.ResolveByIdAsync(connectionId, ct);

        RateLimitScope stateScope = new RateLimitScope(
            _context.RequireChannelCode(),
            connection.ApiKey,
            WildberriesApiMethodRegistry.ContentCardsTrash);

        TimeSpan tolerance = TimeSpan.FromSeconds(Math.Max(0, _options.MaxInProcessWaitSeconds));

        WildberriesRequest request = new WildberriesRequest(
            $"{baseUrl}/content/v2/get/cards/trash",
            HttpMethod.Post,
            stateScope,
            requestJson,
            tolerance,
            connectionId,
            AuthorizationHeader: null);

        try
        {
            WildberriesSendResult<WildberriesGetCardsTrashResponse> result =
                await SendWithDeserializationRetryAsync<WildberriesGetCardsTrashResponse>(request, "trash", ct);

            return ToStatesResponse(result, limit);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "HTTP request failed when retrieving Wildberries trashed product cards.");

            return CreateStatesFailure(null, $"Network error: {ex.Message}");
        }
        catch (TaskCanceledException ex)
        {
            _logger.LogWarning(ex, "Request timeout when retrieving Wildberries trashed product cards.");

            return CreateStatesFailure(null, "Request timeout.");
        }
        catch (JsonException ex)
        {
            _logger.LogError(ex, "Failed to parse Wildberries trash API response.");

            return CreateStatesFailure(null, "Invalid JSON response from API.");
        }
    }

    /// <summary>
    /// Sends one request and retries in-place while the response body fails to deserialize: a single
    /// malformed payload should not fail the whole import job.
    /// </summary>
    private async Task<WildberriesSendResult<T>> SendWithDeserializationRetryAsync<T>(
        WildberriesRequest request,
        string operation,
        CancellationToken ct)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return await _pipeline.SendAsync<T>(request, ct);
            }
            catch (JsonException ex) when (attempt < DeserializationMaxAttempts)
            {
                TimeSpan delay = DeserializationRetryDelay * attempt;

                _logger.LogWarning(
                    ex,
                    "Failed to parse Wildberries {Operation} API response (attempt {Attempt} of {MaxAttempts}). Retrying in {DelayMs} ms.",
                    operation,
                    attempt,
                    DeserializationMaxAttempts,
                    delay.TotalMilliseconds);

                await Task.Delay(delay, ct);
            }
        }
    }

    /// <summary>
    /// Turns one cards answer into the capability's response. Every outcome is reported through
    /// <see cref="ApiResponse{T}"/>: the products import reads the flag and keeps its cursor, so a
    /// throttled or failed page must not surface as an exception.
    /// </summary>
    private ApiResponse<ProductCardsData> ToCardsResponse(
        WildberriesSendResult<WildberriesGetCardsResponse> result)
    {
        if (result.SlotRefused)
        {
            return CreateDeferredCardsResponse(result.RetryAt!.Value);
        }

        if (result.Throttled)
        {
            LogCardsThrottled(result.Signal, result.RetryAt!.Value);

            return CreateCardsFailure(
                (int)result.StatusCode,
                $"Rate limit exceeded. Retry after {result.RetryAt:O}.",
                result.RetryAt);
        }

        if (!result.IsSuccess)
        {
            if (result.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                _logger.LogWarning(
                    "Wildberries cards API returned {StatusCode}. Authentication failed. Response: {Response}",
                    (int)result.StatusCode,
                    result.ErrorBody);

                return CreateCardsFailure(
                    (int)result.StatusCode,
                    $"Authentication failed: {result.StatusCode}");
            }

            _logger.LogWarning(
                "Wildberries cards API returned {StatusCode}. Response: {Response}",
                (int)result.StatusCode,
                result.ErrorBody);

            return CreateCardsFailure(
                (int)result.StatusCode,
                $"API error: {result.StatusCode}");
        }

        if (result.Body == null)
        {
            _logger.LogWarning("Wildberries cards API returned null response body.");

            return CreateCardsFailure(null, "Empty response from API.");
        }

        ProductCardsData data = WildberriesCardMapper.Map(result.Body, _logger);

        _logger.LogInformation(
            "Retrieved {Count} product cards from Wildberries. Total: {Total}, HasNextPage: {HasNext}",
            data.Cards.Count,
            data.TotalCount,
            data.NextCursor != null);

        return new ApiResponse<ProductCardsData>
        {
            IsSuccess = true,
            StatusCode = (int)result.StatusCode,
            Timestamp = _timeProvider.GetUtcNow(),
            Data = data,
        };
    }

    private ApiResponse<ProductStatesData> ToStatesResponse(
        WildberriesSendResult<WildberriesGetCardsTrashResponse> result,
        int limit)
    {
        if (result.SlotRefused)
        {
            return CreateDeferredStatesResponse(result.RetryAt!.Value);
        }

        if (result.Throttled)
        {
            LogCardsThrottled(result.Signal, result.RetryAt!.Value);

            return CreateStatesFailure(
                (int)result.StatusCode,
                $"Rate limit exceeded. Retry after {result.RetryAt:O}.",
                result.RetryAt);
        }

        if (!result.IsSuccess)
        {
            if (result.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                _logger.LogWarning(
                    "Wildberries trash API returned {StatusCode}. Authentication failed. Response: {Response}",
                    (int)result.StatusCode,
                    result.ErrorBody);

                return CreateStatesFailure(
                    (int)result.StatusCode,
                    $"Authentication failed: {result.StatusCode}");
            }

            _logger.LogWarning(
                "Wildberries trash API returned {StatusCode}. Response: {Response}",
                (int)result.StatusCode,
                result.ErrorBody);

            return CreateStatesFailure(
                (int)result.StatusCode,
                $"API error: {result.StatusCode}");
        }

        if (result.Body == null)
        {
            _logger.LogWarning("Wildberries trash API returned null response body.");

            return CreateStatesFailure(null, "Empty response from API.");
        }

        List<ChannelProductState> states = new List<ChannelProductState>();
        List<WildberriesTrashCardDto> cards = result.Body.Cards ?? new List<WildberriesTrashCardDto>();

        foreach (WildberriesTrashCardDto card in cards)
        {
            if (card.NmId == 0)
            {
                continue;
            }

            states.Add(new ChannelProductState
            {
                ExternalProductId = card.NmId.ToString(CultureInfo.InvariantCulture),
                Status = ChannelProductStatus.Trashed,
                ExternalStatus = "trash",
            });
        }

        ProductCardsCursor? nextCursor = null;
        WildberriesTrashCursorResponse? cursor = result.Body.Cursor;

        if (cards.Count >= limit
            && cursor != null
            && !string.IsNullOrWhiteSpace(cursor.TrashedAt)
            && cursor.NmId.HasValue)
        {
            nextCursor = new ProductCardsCursor
            {
                UpdatedAt = cursor.TrashedAt,
                ProductId = cursor.NmId.Value,
            };
        }

        _logger.LogInformation(
            "Retrieved {Count} trashed Wildberries cards. Total: {Total}, HasNextPage: {HasNext}",
            states.Count,
            cursor?.Total ?? cards.Count,
            nextCursor != null);

        return new ApiResponse<ProductStatesData>
        {
            IsSuccess = true,
            StatusCode = (int)result.StatusCode,
            Timestamp = _timeProvider.GetUtcNow(),
            Data = new ProductStatesData
            {
                States = states,
                NextCursor = nextCursor,
                TotalCount = cursor?.Total ?? cards.Count,
            },
        };
    }

    private static string BuildCardsRequestJson(ProductCardsCursor? cursor, int limit)
    {
        WildberriesGetCardsRequest requestBody = new WildberriesGetCardsRequest
        {
            Settings = new WildberriesCardSettings
            {
                Cursor = new WildberriesCursorRequest
                {
                    Limit = limit,
                    UpdatedAt = cursor?.UpdatedAt,
                    NmId = cursor?.ProductId
                },
                Filter = new WildberriesCardFilter()
            },
            Filter = new WildberriesCardFilter()
        };

        return JsonSerializer.Serialize(requestBody, new JsonSerializerOptions
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        });
    }

    private static string BuildTrashRequestJson(ProductCardsCursor? cursor, int limit)
    {
        WildberriesGetCardsTrashRequest requestBody = new WildberriesGetCardsTrashRequest
        {
            Settings = new WildberriesTrashCardSettings
            {
                Sort = new WildberriesTrashSort { Ascending = true },
                Cursor = new WildberriesTrashCursorRequest
                {
                    Limit = limit,
                    TrashedAt = cursor?.UpdatedAt,
                    NmId = cursor != null ? cursor.ProductId : null,
                },
            },
        };

        return JsonSerializer.Serialize(requestBody, new JsonSerializerOptions
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        });
    }

    private ApiResponse<ProductStatesData> CreateStatesFailure(
        int? statusCode, string message, DateTimeOffset? retryAt = null)
    {
        return new ApiResponse<ProductStatesData>
        {
            IsSuccess = false,
            ErrorMessage = message,
            StatusCode = statusCode,
            RetryAt = retryAt,
            Timestamp = _timeProvider.GetUtcNow(),
            Data = new ProductStatesData(),
        };
    }

    private ApiResponse<ProductStatesData> CreateDeferredStatesResponse(DateTimeOffset nextAllowedAt)
    {
        _logger.LogInformation(
            "Wildberries trash request was not issued: the rate limiter has not released the " +
            "next slot for method {Method} until {NextAllowed:O}.",
            WildberriesApiMethodRegistry.ContentCardsTrash,
            nextAllowedAt);

        return CreateStatesFailure(
            429,
            $"Rate limit: slot not available until {nextAllowedAt:O}.",
            nextAllowedAt);
    }

    private ApiResponse<ProductCardsData> CreateDeferredCardsResponse(DateTimeOffset nextAllowedAt)
    {
        _logger.LogInformation(
            "Wildberries cards request was not issued: the rate limiter has not released the " +
            "next slot for method {Method} until {NextAllowed:O}.",
            WildberriesApiMethodRegistry.ContentCardsList,
            nextAllowedAt);

        return new ApiResponse<ProductCardsData>
        {
            IsSuccess = false,
            ErrorMessage = $"Rate limit: slot not available until {nextAllowedAt:O}.",
            StatusCode = 429,
            RetryAt = nextAllowedAt,
            Timestamp = _timeProvider.GetUtcNow(),
            Data = new ProductCardsData
            {
                Cards = new List<ChannelProductCard>(),
                TotalCount = 0
            }
        };
    }

    private void LogCardsThrottled(RateLimitSignal signal, DateTimeOffset retryAt)
    {
        _logger.LogWarning(
            "Wildberries cards API rate limit exceeded (x-request-id {RequestId}, " +
            "limit={Limit}, remaining={Remaining}, retry={RetrySeconds}s, reset={ResetSeconds}s). " +
            "The next attempt is not due before {NextAttempt:O}.",
            signal.RequestId,
            signal.Limit,
            signal.Remaining,
            signal.RetrySeconds,
            signal.ResetSeconds,
            retryAt);
    }

    private ApiResponse<ProductCardsData> CreateCardsFailure(
        int? statusCode, string message, DateTimeOffset? retryAt = null)
    {
        return new ApiResponse<ProductCardsData>
        {
            IsSuccess = false,
            ErrorMessage = message,
            StatusCode = statusCode,
            RetryAt = retryAt,
            Timestamp = _timeProvider.GetUtcNow(),
            Data = new ProductCardsData
            {
                Cards = new List<ChannelProductCard>(),
                TotalCount = 0
            }
        };
    }
}
