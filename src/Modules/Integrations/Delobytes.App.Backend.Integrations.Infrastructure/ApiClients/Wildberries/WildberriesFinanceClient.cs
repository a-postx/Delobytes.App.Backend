using System.Globalization;
using System.Net;
using System.Text.Json;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Application.Models;
using Delobytes.App.Backend.Integrations.Application.Options;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Domain.Enums;
using Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.RateLimiting;
using Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.Wildberries.Dtos;
using Microsoft.Extensions.Logging;

namespace Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.Wildberries;

/// <summary>
/// Wildberries weekly detailed sales report. The cursor is the report's <c>rrdId</c>; a short page
/// is the end of the report, because the API has no explicit end marker.
/// </summary>
internal sealed class WildberriesFinanceClient : IFinanceEntriesSource
{
    private readonly WildberriesRequestPipeline _pipeline;
    private readonly WildberriesContext _context;
    private readonly IConnectionResolver _connectionResolver;
    private readonly WildberriesImportOptions _options;
    private readonly ILogger _logger;

    public WildberriesFinanceClient(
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

    /// <inheritdoc cref="IFinanceEntriesSource.GetFinanceEntriesAsync"/>
    public async Task<FinanceEntriesPage> GetFinanceEntriesAsync(
        Guid connectionId,
        FinanceEntriesRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        string baseUrl = await _context.GetEndpointUrlAsync(ChannelEndpointType.Finance, cancellationToken);

        Connection connection = await _connectionResolver.ResolveByIdAsync(connectionId, cancellationToken);

        RateLimitScope scope = new RateLimitScope(
            _context.RequireChannelCode(),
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
}
