using Delobytes.App.Backend.Contracts.Observability;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Application.Options;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Delobytes.App.Backend.Integrations.Infrastructure.ApiClients;

/// <summary>
/// DelegatingHandler that persists a verbatim copy of every marketplace API request/response
/// pair for audit purposes (table RawApiResponses).
/// </summary>
/// <remarks>
/// Positioned between the channel's auth handler and the retry/resilience handler, so it
/// observes exactly one row per real HTTP attempt: resilience-driven retries each produce their
/// own HttpRequestMessage and therefore their own captured row, while a single logical API call
/// that succeeds on the first attempt produces exactly one.
///
/// Message handlers added via <c>AddHttpMessageHandler</c> are built from a dedicated
/// HttpClientFactory handler-lifetime DI scope, not from the scope of the code that issued the
/// HTTP call.
/// </remarks>
public class RawApiResponseCaptureHandler : DelegatingHandler
{
    private const int MaxEndpointLength = 500;
    private const int MaxRequestIdLength = 100;
    private const string RequestIdHeaderName = "x-request-id";

    private readonly IJobRunExecutionContext _jobRunExecutionContext;
    private readonly IRawApiResponseRepository _rawApiResponseRepository;
    private readonly ILogger<RawApiResponseCaptureHandler> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly int _maxPayloadBytes;

    public RawApiResponseCaptureHandler(
        IJobRunExecutionContext jobRunExecutionContext,
        IRawApiResponseRepository rawApiResponseRepository,
        ILogger<RawApiResponseCaptureHandler> logger,
        TimeProvider timeProvider,
        IOptions<RawApiResponseCaptureOptions>? options = null)
    {
        _jobRunExecutionContext = jobRunExecutionContext;
        _rawApiResponseRepository = rawApiResponseRepository;
        _logger = logger;
        _timeProvider = timeProvider;
        _maxPayloadBytes = options?.Value.MaxPayloadBytes > 0
            ? options.Value.MaxPayloadBytes
            : RawApiResponseCaptureOptions.DefaultMaxPayloadBytes;
    }

    /// <inheritdoc/>
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        // RawApiResponse.JobRunId is a required FK. Calls made outside JobRun processing
        // (e.g. seller-info lookup during connection setup) have nothing valid to attribute the
        // audit row to, so they pass through uncaptured rather than violating the constraint.
        Guid? jobRunId = _jobRunExecutionContext.JobRunId;

        if (jobRunId is null)
        {
            return await base.SendAsync(request, cancellationToken);
        }

        string requestBody = request.Content is null
            ? string.Empty
            : await request.Content.ReadAsStringAsync(cancellationToken);

        string endpoint = GetEndpoint(request);
        DateTimeOffset startedAt = _timeProvider.GetUtcNow();

        try
        {
            HttpResponseMessage response = await base.SendAsync(request, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                DelobytesMetrics.RecordChannelRequestFailed(
                    _jobRunExecutionContext.ChannelCode ?? "unknown",
                    (int)response.StatusCode);
            }

            // Buffers the content into memory: this read does not consume the stream the API
            // client still needs to deserialize afterwards (HttpContent replays buffered reads).
            string responseBody = await response.Content.ReadAsStringAsync(cancellationToken);

            await CaptureAsync(
                jobRunId.Value,
                request,
                response,
                endpoint,
                requestBody,
                responseBody,
                (int)response.StatusCode,
                startedAt,
                cancellationToken);

            return response;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or TimeoutException)
        {
            // Network-level failures (including retries exhausted by the resilience handler
            // further down the pipeline) never reach the API client as an HttpResponseMessage,
            // so this is the only place able to record that the call was attempted at all.
            DelobytesMetrics.RecordChannelRequestFailed(
                _jobRunExecutionContext.ChannelCode ?? "unknown",
                0);

            await CaptureAsync(
                jobRunId.Value,
                request,
                response: null,
                endpoint,
                requestBody,
                $"{ex.GetType().Name}: {ex.Message}",
                httpStatusCode: 0,
                startedAt,
                cancellationToken);

            throw;
        }
    }

    private static string GetEndpoint(HttpRequestMessage request)
    {
        string endpoint = request.RequestUri?.PathAndQuery ?? request.RequestUri?.ToString() ?? string.Empty;

        return endpoint.Length > MaxEndpointLength
            ? endpoint[..MaxEndpointLength]
            : endpoint;
    }

    private string CapPayload(string payload)
    {
        if (string.IsNullOrEmpty(payload) || payload.Length <= _maxPayloadBytes)
        {
            return payload;
        }

        _logger.LogWarning(
            "Raw API payload truncated at {MaxBytes} characters; the full length is {FullLength} characters.",
            _maxPayloadBytes,
            payload.Length);

        return string.Concat(
            payload.AsSpan(0, _maxPayloadBytes),
            $" [truncated; {payload.Length} bytes]");
    }


    /// <summary>
    /// Reads the channel's correlation id. Taken from the response where one exists, otherwise from
    /// the request headers: the retry policy copies headers onto every attempt, so the value stays
    /// recoverable on a call that failed before a response existed.
    /// </summary>
    private static string? ReadRequestId(HttpRequestMessage request, HttpResponseMessage? response)
    {
        string? value = null;

        if (response is not null)
        {
            response.Headers.TryGetValues(RequestIdHeaderName, out IEnumerable<string>? fromResponse);
            value = fromResponse?.FirstOrDefault();
        }

        if (string.IsNullOrEmpty(value))
        {
            request.Headers.TryGetValues(RequestIdHeaderName, out IEnumerable<string>? fromRequest);
            value = fromRequest?.FirstOrDefault();
        }

        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        return value.Length > MaxRequestIdLength
            ? value[..MaxRequestIdLength]
            : value;
    }

    private async Task CaptureAsync(
        Guid jobRunId,
        HttpRequestMessage request,
        HttpResponseMessage? response,
        string endpoint,
        string requestBody,
        string responseBody,
        int httpStatusCode,
        DateTimeOffset receivedAt,
        CancellationToken cancellationToken)
    {
        RawApiResponse rawResponse = new RawApiResponse
        {
            JobRunId = jobRunId,
            ConnectionId = _jobRunExecutionContext.ConnectionId,
            ChannelId = _jobRunExecutionContext.ChannelId,
            ChannelRequestId = ReadRequestId(request, response),
            Endpoint = endpoint,
            RequestPayload = CapPayload(requestBody),
            ResponsePayload = CapPayload(responseBody),
            HttpStatusCode = httpStatusCode,
            ReceivedAt = receivedAt,
        };

        try
        {
            _rawApiResponseRepository.Add(rawResponse);
            await _rawApiResponseRepository.SaveChangesAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Audit logging must never break the API call it is observing.
            _logger.LogError(ex, "Failed to persist raw API response for JobRun {JobRunId}", jobRunId);
        }
    }
}
