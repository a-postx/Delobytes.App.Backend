namespace Delobytes.App.Backend.Identity.Application.Models;

/// <summary>
/// Client information captured when a session is created.
/// </summary>
/// <param name="UserAgent">Request User-Agent header, when present.</param>
/// <param name="IpAddress">Client IP address, when present.</param>
public sealed record SessionMetadata(string? UserAgent, string? IpAddress);
