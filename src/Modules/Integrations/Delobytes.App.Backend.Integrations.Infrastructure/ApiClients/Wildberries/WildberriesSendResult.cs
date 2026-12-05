using System.Net;
using Delobytes.App.Backend.Integrations.Application.Models;

namespace Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.Wildberries;

/// <summary>
/// What a Wildberries endpoint answered, before any caller-specific page is built. Never throws on
/// an HTTP status: the caller decides whether a 401 is a credential problem, a 429 a deferral, or a
/// 5xx a failed run.
/// </summary>
/// <typeparam name="T">Shape the response body was read into.</typeparam>
internal sealed class WildberriesSendResult<T>
{
    private WildberriesSendResult()
    {
    }

    /// <summary>
    /// Gets a value indicating whether no request was issued because the limiter had not released
    /// the next slot.
    /// </summary>
    public bool SlotRefused { get; private init; }

    /// <summary>
    /// Gets a value indicating whether the request was issued and answered with <c>429</c>.
    /// </summary>
    public bool Throttled { get; private init; }

    public bool IsSuccess { get; private init; }

    public HttpStatusCode StatusCode { get; private init; }

    /// <summary>
    /// Gets the instant the caller may retry: the stored slot when the limiter refused, or the
    /// server-advised instant after a <c>429</c>.
    /// </summary>
    public DateTimeOffset? RetryAt { get; private init; }

    /// <summary>Gets the parsed rate-limit headers of the response, or an empty signal when no
    /// request was issued.</summary>
    public RateLimitSignal Signal { get; private init; } = new();

    /// <summary>Gets the error body, truncated for logging. Null for a refused or successful call.</summary>
    public string? ErrorBody { get; private init; }

    public T? Body { get; private init; }

    public static WildberriesSendResult<T> Refused(DateTimeOffset retryAt)
    {
        return new WildberriesSendResult<T>
        {
            SlotRefused = true,
            RetryAt = retryAt,
            StatusCode = HttpStatusCode.TooManyRequests,
        };
    }

    public static WildberriesSendResult<T> RateLimited(
        RateLimitSignal signal, DateTimeOffset retryAt, string? errorBody)
    {
        return new WildberriesSendResult<T>
        {
            Throttled = true,
            RetryAt = retryAt,
            StatusCode = HttpStatusCode.TooManyRequests,
            Signal = signal,
            ErrorBody = errorBody,
        };
    }

    public static WildberriesSendResult<T> Failed(
        HttpStatusCode status, RateLimitSignal signal, string? errorBody)
    {
        return new WildberriesSendResult<T>
        {
            StatusCode = status,
            Signal = signal,
            ErrorBody = errorBody,
        };
    }

    public static WildberriesSendResult<T> Ok(HttpStatusCode status, RateLimitSignal signal, T? body)
    {
        return new WildberriesSendResult<T>
        {
            IsSuccess = true,
            StatusCode = status,
            Signal = signal,
            Body = body,
        };
    }
}
