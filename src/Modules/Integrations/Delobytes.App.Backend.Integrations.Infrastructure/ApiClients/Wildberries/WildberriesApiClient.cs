using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Delobytes.App.Backend.Contracts.Catalog;
using Delobytes.App.Backend.Integrations.Application.DTOs;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Application.Models;
using Delobytes.App.Backend.Integrations.Application.Options;
using Delobytes.App.Backend.Integrations.Application.Orders;
using Delobytes.App.Backend.Integrations.Application.SalesChannels;
using Delobytes.App.Backend.Integrations.Contracts.Models;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Domain.Enums;
using Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.RateLimiting;
using Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.Wildberries.Dtos;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.Wildberries;

/// <summary>
/// Wildberries marketplace API client implementation. Owns endpoint selection, authentication
/// identity and the meaning of each answer; the transport, the pacing and the limiter feedback are
/// <see cref="WildberriesRequestPipeline"/>'s. Turning a response into snapshots belongs to
/// <see cref="WildberriesOrderMapper"/> and <see cref="WildberriesCardMapper"/>.
/// </summary>
public class WildberriesApiClient : IChannelApiClient, IProductsSource, IProductStateSource, IOrdersSource, IChannelApiClientTemplateBinder, IFinanceEntriesSource
{
    private const int DeserializationMaxAttempts = 3;

    private static readonly TimeSpan DefaultDeserializationRetryDelay = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// Wildberries has operated on a fixed UTC+3 offset (no DST) since 2014; the orders API
    /// takes dates in this local time and does not accept a time zone designator.
    /// </summary>
    private static readonly TimeSpan MoscowOffset = OrdersWindowPlanner.MoscowTime;

    private readonly IEndpointResolver _endpointResolver;
    private readonly IConnectionResolver _connectionResolver;
    private readonly ILogger<WildberriesApiClient> _logger;
    private readonly WildberriesImportOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly WildberriesRequestPipeline _pipeline;

    private Guid? _templateId;

    private string? _channelCode;

    /// <summary>
    /// Base delay before retrying a response body that failed to deserialize. Exposed as a
    /// settable property rather than a constructor parameter so the container keeps a single
    /// unambiguous constructor; tests shorten it to keep retry assertions fast.
    /// </summary>
    internal TimeSpan DeserializationRetryDelay { get; set; } = DefaultDeserializationRetryDelay;

    /// <inheritdoc/>
    public string ChannelCode
    {
        get
        {
            return _channelCode ?? throw new InvalidOperationException(
            "Template must be bound before reading ChannelCode. Obtain the client from IChannelApiClientFactory.");
        }
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="WildberriesApiClient"/> class.
    /// </summary>
    public WildberriesApiClient(
        HttpClient httpClient,
        IEndpointResolver endpointResolver,
        IConnectionResolver connectionResolver,
        [FromKeyedServices(ChannelCatalog.WildberriesCode)] IChannelRateLimiter rateLimiter,
        IOptions<WildberriesImportOptions> options,
        ILogger<WildberriesApiClient> logger,
        TimeProvider timeProvider)
    {
        _endpointResolver = endpointResolver;
        _connectionResolver = connectionResolver;
        _options = options.Value;
        _logger = logger;
        _timeProvider = timeProvider;
        _pipeline = new WildberriesRequestPipeline(httpClient, rateLimiter, logger, timeProvider);
    }

    /// <summary>
    /// Binds this client instance to a system channel template.
    /// Both the template identity and the channel code are written here and nowhere else, so
    /// they cannot disagree.
    /// </summary>
    /// <param name="template">System channel template whose endpoints should be used.</param>
    public void SetTemplate(SystemChannelTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);

        _templateId = template.Id;
        _channelCode = template.Code;
    }

    /// <inheritdoc/>
    public async Task<AccountInfo?> GetAccountInfoAsync(
        Guid? connectionId,
        string apiKey,
        string? apiSecret,
        Dictionary<string, string>? settings,
        CancellationToken ct)
    {
        Guid templateId = RequireTemplateId();

        string baseUrl = await _endpointResolver.GetEndpointUrlAsync(
            templateId,
            ChannelEndpointType.Common,
            ct);

        // The explicit header below is what the request actually authenticates with, so it is also
        // what the limiter must pace on: resolving the persisted Connection here would pace a
        // different key whenever the caller validates a candidate key that is not stored yet.
        RateLimitScope scope = new RateLimitScope(
            ChannelCode,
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

    /// <inheritdoc/>
    public IReadOnlyList<ProductStateScope> StateScopes { get; } = new[]
    {
        ProductStateScope.Trashed,
    };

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

        Guid templateId = RequireTemplateId();

        if (limit < 1 || limit > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(limit), "Limit must be between 1 and 100.");
        }

        string baseUrl = await _endpointResolver.GetEndpointUrlAsync(
            templateId,
            ChannelEndpointType.Content,
            ct);

        string requestJson = BuildTrashRequestJson(cursor, limit);

        Connection connection = await _connectionResolver.ResolveByIdAsync(connectionId, ct);

        RateLimitScope stateScope = new RateLimitScope(
            ChannelCode,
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

        for (int attempt = 1; ; attempt++)
        {
            try
            {
                WildberriesSendResult<WildberriesGetCardsTrashResponse> result =
                    await _pipeline.SendAsync<WildberriesGetCardsTrashResponse>(request, ct);

                return ToStatesResponse(result, limit);
            }
            catch (JsonException ex) when (attempt < DeserializationMaxAttempts)
            {
                TimeSpan delay = DeserializationRetryDelay * attempt;

                _logger.LogWarning(
                    ex,
                    "Failed to parse Wildberries trash API response (attempt {Attempt} of {MaxAttempts}). Retrying in {DelayMs} ms.",
                    attempt,
                    DeserializationMaxAttempts,
                    delay.TotalMilliseconds);

                await Task.Delay(delay, ct);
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
    }

    /// <inheritdoc/>
    public async Task<ApiResponse<ProductCardsData>> GetProductCardsAsync(
        Guid connectionId,
        ProductCardsCursor? cursor,
        int limit,
        CancellationToken ct)
    {
        Guid templateId = RequireTemplateId();

        if (limit < 1 || limit > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(limit), "Limit must be between 1 and 100.");
        }

        string baseUrl = await _endpointResolver.GetEndpointUrlAsync(
            templateId,
            ChannelEndpointType.Content,
            ct);

        string requestJson = BuildCardsRequestJson(cursor, limit);

        Connection connection = await _connectionResolver.ResolveByIdAsync(connectionId, ct);

        RateLimitScope scope = new RateLimitScope(
            ChannelCode,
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

        for (int attempt = 1; ; attempt++)
        {
            try
            {
                WildberriesSendResult<WildberriesGetCardsResponse> result =
                    await _pipeline.SendAsync<WildberriesGetCardsResponse>(request, ct);

                return ToCardsResponse(result);
            }
            catch (JsonException ex) when (attempt < DeserializationMaxAttempts)
            {
                // Retried in-place: a single malformed payload should not fail the whole import job.
                TimeSpan delay = DeserializationRetryDelay * attempt;

                _logger.LogWarning(
                    ex,
                    "Failed to parse Wildberries cards API response (attempt {Attempt} of {MaxAttempts}). Retrying in {DelayMs} ms.",
                    attempt,
                    DeserializationMaxAttempts,
                    delay.TotalMilliseconds);

                await Task.Delay(delay, ct);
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
    }

    /// <inheritdoc cref="IOrdersSource.GetOrdersAsync"/>
    ///
    /// <remarks>
    /// The underlying endpoint (<c>/api/v1/supplier/orders</c>) accepts only <c>dateFrom</c> and
    /// <c>flag</c>: there is no server-side <c>dateTo</c> and no page size, so
    /// <see cref="OrdersRequest.DateTo"/> is applied client-side after the fetch.
    /// </remarks>
    public async Task<OrdersPage> GetOrdersAsync(
        Guid connectionId, OrdersRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        Guid templateId = RequireTemplateId();

        if (request.Schema != null)
        {
            throw new ArgumentException(
                "Wildberries does not support OrdersRequest.Schema; it is an Ozon-specific concept.",
                nameof(request));
        }

        DateTimeOffset dateFromMsk = request.DateFrom.ToOffset(MoscowOffset);
        DateTimeOffset dateToMsk = request.DateTo.ToOffset(MoscowOffset);

        // Rejected before the pacing slot is taken: a rejected request must not consume one of the
        // scarce calls, and a silently partial day is the defect this guard exists to prevent.
        if (request.Selection == OrdersSelectionMode.Placed && dateFromMsk.Date != dateToMsk.Date)
        {
            throw new ArgumentException(
                $"flag=1 selects orders of a single calendar day, but the requested window spans " +
                $"{dateFromMsk:yyyy-MM-dd} to {dateToMsk:yyyy-MM-dd} MSK. Request one day at a time.",
                nameof(request));
        }

        string baseUrl = await _endpointResolver.GetEndpointUrlAsync(
            templateId,
            ChannelEndpointType.Statistics,
            cancellationToken);

        Connection connection = await _connectionResolver.ResolveByIdAsync(connectionId, cancellationToken);

        RateLimitScope scope = BuildOrdersScope(connection.ApiKey);

        WildberriesRequest wbRequest = new WildberriesRequest(
            BuildOrdersUrl(baseUrl, dateFromMsk, request.Selection),
            HttpMethod.Get,
            scope,
            Body: null,
            SlotWaitTolerance: null,
            connectionId,
            AuthorizationHeader: null);

        WildberriesSendResult<List<WildberriesOrderDto>> result =
            await _pipeline.SendAsync<List<WildberriesOrderDto>>(wbRequest, cancellationToken);

        if (result.SlotRefused)
        {
            // Not a failure and not an empty day: the caller keeps its cursor and returns later.
            _logger.LogInformation(
                "Wildberries orders request for connection {ConnectionId} was not issued: the rate " +
                "limiter has not released the next slot for method {Method} yet.",
                connectionId,
                scope.Method);

            return CreateThrottledPage(result.RetryAt!.Value);
        }

        if (result.Throttled)
        {
            return HandleThrottledOrders(connection.ApiKey, connectionId, result);
        }

        if (!result.IsSuccess)
        {
            _logger.LogWarning(
                "Wildberries orders API returned {StatusCode} (x-request-id {RequestId}). Response: {Response}",
                (int)result.StatusCode,
                result.Signal.RequestId,
                result.ErrorBody);

            throw new HttpRequestException(
                $"Wildberries orders API returned {(int)result.StatusCode}.",
                null,
                result.StatusCode);
        }

        List<WildberriesOrderDto> rows = result.Body ?? new List<WildberriesOrderDto>();

        return CreateOrdersPage(rows, request, dateFromMsk);
    }

    /// <inheritdoc/>
    public async Task<FinanceEntriesPage> GetFinanceEntriesAsync(
        Guid connectionId,
        FinanceEntriesRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        Guid templateId = RequireTemplateId();

        string baseUrl = await _endpointResolver.GetEndpointUrlAsync(
            templateId,
            ChannelEndpointType.Finance,
            cancellationToken);

        Connection connection = await _connectionResolver.ResolveByIdAsync(connectionId, cancellationToken);

        RateLimitScope scope = new RateLimitScope(
            ChannelCode,
            connection.ApiKey,
            WildberriesApiMethodRegistry.FinanceSalesReportsDetailed);

        long rrdId = ParseFinanceCursor(request.Cursor);
        int limit = ResolveFinancePageLimit();

        WildberriesRequest wbRequest = new WildberriesRequest(
            $"{baseUrl}/api/finance/v1/sales-reports/detailed",
            HttpMethod.Post,
            scope,
            BuildFinanceBody(request, rrdId, limit),
            SlotWaitTolerance: null,
            connectionId,
            AuthorizationHeader: null);

        WildberriesSendResult<List<WildberriesFinanceReportRow>> result =
            await _pipeline.SendAsync<List<WildberriesFinanceReportRow>>(wbRequest, cancellationToken);

        return ToFinancePage(result, limit);
    }

    private Guid RequireTemplateId()
    {
        return _templateId ?? throw new InvalidOperationException(
            "Template must be bound before calling API methods. Obtain the client from IChannelApiClientFactory.");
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

    private static string BuildOrdersUrl(
        string baseUrl, DateTimeOffset dateFromMsk, OrdersSelectionMode selection)
    {
        string dateFromParameter = Uri.EscapeDataString(
            dateFromMsk.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture));

        return $"{baseUrl}/api/v1/supplier/orders?dateFrom={dateFromParameter}&flag={(int)selection}";
    }

    private static long ParseFinanceCursor(string? cursor)
    {
        if (string.IsNullOrEmpty(cursor))
        {
            return 0;
        }

        long.TryParse(cursor, NumberStyles.Integer, CultureInfo.InvariantCulture, out long rrdId);

        return rrdId;
    }

    private int ResolveFinancePageLimit()
    {
        return _options.FinanceReportPageLimit > 0 ? _options.FinanceReportPageLimit : 20000;
    }

    private static string BuildFinanceBody(FinanceEntriesRequest request, long rrdId, int limit)
    {
        object body = new
        {
            dateFrom = request.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            dateTo = request.To.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            period = "weekly",
            limit,
            rrdId,
            fields = WildberriesFinanceMapper.Fields,
        };

        return JsonSerializer.Serialize(body);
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

    private static OrdersPage CreateThrottledPage(DateTimeOffset retryAt)
    {
        return new OrdersPage
        {
            Orders = new List<ChannelOrderSnapshot>(),
            HasMore = false,
            CoveredUntil = null,
            Throttled = true,
            RetryAt = retryAt,
            RowsWithoutIdentity = 0
        };
    }

    private OrdersPage CreateOrdersPage(
        List<WildberriesOrderDto> rows, OrdersRequest request, DateTimeOffset dateFromMsk)
    {
        int maxRows = _options.MaxOrdersPerResponse > 0
            ? _options.MaxOrdersPerResponse
            : WildberriesImportOptions.DefaultMaxOrdersPerResponse;

        WildberriesOrderMappingResult mappingResult =
            WildberriesOrderMapper.Map(rows, request, maxRows, _logger);

        _logger.LogInformation(
            "Retrieved {Count} orders from Wildberries (flag={Flag}, dateFrom={DateFrom}, hasMore={HasMore}, coveredUntil={CoveredUntil}, rowsWithoutIdentity={RowsWithoutIdentity}).",
            mappingResult.Orders.Count,
            (int)request.Selection,
            dateFromMsk,
            mappingResult.HasMore,
            mappingResult.CoveredUntil,
            mappingResult.RowsWithoutIdentity);

        return new OrdersPage
        {
            Orders = mappingResult.Orders,
            HasMore = mappingResult.HasMore,
            CoveredUntil = mappingResult.CoveredUntil,
            RowsWithoutIdentity = mappingResult.RowsWithoutIdentity
        };
    }

    /// <summary>
    /// Turns one finance answer into the capability's page. An unknown token scope is a hard error:
    /// retrying cannot add the missing category, so it is thrown instead of reported as a deferral.
    /// </summary>
    private FinanceEntriesPage ToFinancePage(
        WildberriesSendResult<List<WildberriesFinanceReportRow>> result, int limit)
    {
        if (result.SlotRefused)
        {
            return new FinanceEntriesPage
            {
                Throttled = true,
                RetryAt = result.RetryAt,
            };
        }

        if (result.Throttled)
        {
            _logger.LogWarning(
                "Wildberries finance report was throttled (429, x-request-id {RequestId}); the next attempt is not due before {NextAttempt:O}.",
                result.Signal.RequestId,
                result.RetryAt);

            return new FinanceEntriesPage
            {
                Throttled = true,
                RetryAt = result.RetryAt,
            };
        }

        if (result.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            _logger.LogWarning(
                "Wildberries finance report rejected the token with {StatusCode}. The token must have the «Финансы» category enabled. Response: {Response}",
                (int)result.StatusCode,
                result.ErrorBody);

            throw new UnauthorizedAccessException(
                $"Wildberries finance API returned {(int)result.StatusCode}. Enable the «Финансы» category for the token; retrying cannot fix a missing scope.");
        }

        if (!result.IsSuccess)
        {
            _logger.LogWarning(
                "Wildberries finance API returned {StatusCode} (x-request-id {RequestId}). Response: {Response}",
                (int)result.StatusCode,
                result.Signal.RequestId,
                result.ErrorBody);

            throw new HttpRequestException(
                $"Wildberries finance API returned {(int)result.StatusCode}.",
                null,
                result.StatusCode);
        }

        if (result.StatusCode == HttpStatusCode.NoContent)
        {
            return new FinanceEntriesPage { IsComplete = true };
        }

        List<WildberriesFinanceReportRow> rows = result.Body ?? new List<WildberriesFinanceReportRow>();

        WildberriesFinanceMappingResult mappingResult = WildberriesFinanceMapper.Map(rows);

        // The report has no explicit end marker: the API returns fewer rows than the requested
        // limit only on the last page. Reporting every non-empty page as "more follows" made the
        // reader issue one extra request per window, and under the one-request-per-minute finance
        // allowance that extra request deferred the whole window on every attempt.
        bool isLastPage = rows.Count < limit;

        string? nextCursor = isLastPage
            ? null
            : rows[^1].RrdId.ToString(CultureInfo.InvariantCulture);

        return new FinanceEntriesPage
        {
            Entries = mappingResult.Entries,
            NextCursor = nextCursor,
            Diagnostics = mappingResult.Diagnostics,
            IsComplete = isLastPage,
        };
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

    private RateLimitScope BuildOrdersScope(string apiKey)
    {
        return new RateLimitScope(
            ChannelCode, apiKey, WildberriesApiMethodRegistry.SupplierOrders);
    }

    private OrdersPage HandleThrottledOrders(
        string apiKey,
        Guid connectionId,
        WildberriesSendResult<List<WildberriesOrderDto>> result)
    {
        RateLimitSignal signal = result.Signal;
        DateTimeOffset retryAt = result.RetryAt!.Value;

        _logger.LogWarning(
            "Wildberries orders API throttled the request (429): connection {ConnectionId}, method " +
            "{Method}, key fingerprint {KeyFingerprint}, x-request-id {RequestId}, " +
            "x-ratelimit-limit {Limit}, x-ratelimit-remaining {Remaining}, " +
            "x-ratelimit-retry {RetrySeconds}s, x-ratelimit-reset {ResetSeconds}s. " +
            "Retry is taken from x-ratelimit-retry, not from x-ratelimit-reset. Response: {Response}",
            connectionId,
            WildberriesApiMethodRegistry.SupplierOrders,
            ApiKeyFingerprint.Compute(apiKey),
            signal.RequestId,
            signal.Limit,
            signal.Remaining,
            signal.RetrySeconds,
            signal.ResetSeconds,
            result.ErrorBody);

        return CreateThrottledPage(retryAt);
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
