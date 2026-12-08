namespace Delobytes.App.Backend.Notifications.Application.Interfaces;

/// <summary>
/// Outcome of a single provider call.
/// </summary>
public sealed record EmailSendResult(bool Accepted, string? ProviderMessageId, string? Error);
