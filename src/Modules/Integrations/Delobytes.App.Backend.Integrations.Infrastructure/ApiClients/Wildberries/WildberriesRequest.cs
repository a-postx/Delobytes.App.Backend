using Delobytes.App.Backend.Integrations.Application.Interfaces;

namespace Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.Wildberries;

/// <summary>
/// One Wildberries call: a ready URL and body, metered under one limiter scope.
/// </summary>
/// <param name="Url">Absolute request URL, including the resolved endpoint base URL.</param>
/// <param name="Method">HTTP method of the call.</param>
/// <param name="Scope">Rate-limit scope the call is paced and reported under.</param>
/// <param name="Body">Serialized JSON body, or null for a request without one.</param>
/// <param name="SlotWaitTolerance">
/// Null means "do not wait": a slot that is not free now becomes a refusal. A value absorbs a short
/// pacing wait in-process and defers only a refusal beyond it.
/// </param>
/// <param name="ConnectionId">
/// Connection the call belongs to, forwarded to <see cref="WildberriesAuthHandler"/>. Null means the
/// caller supplies its own authorization and no connection is resolved.
/// </param>
/// <param name="AuthorizationHeader">
/// Explicit <c>Authorization</c> value that takes precedence over the handler's connection-based
/// resolution. Used when the key being checked is not persisted yet.
/// </param>
internal sealed record WildberriesRequest(
    string Url,
    HttpMethod Method,
    RateLimitScope Scope,
    string? Body,
    TimeSpan? SlotWaitTolerance,
    Guid? ConnectionId,
    string? AuthorizationHeader);
