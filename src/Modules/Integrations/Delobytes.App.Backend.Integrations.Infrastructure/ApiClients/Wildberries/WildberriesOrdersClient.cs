using System.Globalization;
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
using Microsoft.Extensions.Logging;

namespace Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.Wildberries;

/// <summary>
/// Wildberries orders. The endpoint (<c>/api/v1/supplier/orders</c>) accepts only <c>dateFrom</c> and
/// <c>flag</c>: there is no server-side <c>dateTo</c> and no page size, so
/// <see cref="OrdersRequest.DateTo"/> is applied client-side after the fetch.
/// </summary>
internal sealed class WildberriesOrdersClient : IOrdersSource
{
    /// <summary>
    /// Wildberries has operated on a fixed UTC+3 offset (no DST) since 2014; the orders API
    /// takes dates in this local time and does not accept a time zone designator.
    /// </summary>
    private static readonly TimeSpan MoscowOffset = OrdersWindowPlanner.MoscowTime;

    private readonly WildberriesRequestPipeline _pipeline;
    private readonly WildberriesContext _context;
    private readonly IConnectionResolver _connectionResolver;
    private readonly WildberriesImportOptions _options;
    private readonly ILogger _logger;

    public WildberriesOrdersClient(
        WildberriesRequestPipeline pipeline,
        WildberriesContext context,
        IConnectionResolver connectionResolver,
        WildberriesImportOptions options,
        ILogger logger)
    {
        _pipeline = pipeline;
        _context = context;
        _connectionResolver = connectionResolver;
        _options = options;
        _logger = logger;
    }

    /// <inheritdoc cref="IOrdersSource.GetOrdersAsync"/>
    public async Task<OrdersPage> GetOrdersAsync(
        Guid connectionId, OrdersRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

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

        string baseUrl = await _context.GetEndpointUrlAsync(ChannelEndpointType.Statistics, cancellationToken);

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

    private static string BuildOrdersUrl(
        string baseUrl, DateTimeOffset dateFromMsk, OrdersSelectionMode selection)
    {
        string dateFromParameter = Uri.EscapeDataString(
            dateFromMsk.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture));

        return $"{baseUrl}/api/v1/supplier/orders?dateFrom={dateFromParameter}&flag={(int)selection}";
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

    private RateLimitScope BuildOrdersScope(string apiKey)
    {
        return new RateLimitScope(
            _context.RequireChannelCode(), apiKey, WildberriesApiMethodRegistry.SupplierOrders);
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
}
