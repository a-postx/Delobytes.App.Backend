using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Application.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;

namespace Delobytes.App.Backend.Identity.Infrastructure.Services;

/// <summary>
/// Reads the client User-Agent and IP address from the current HTTP request.
/// </summary>
public sealed class HttpSessionMetadataProvider : ISessionMetadataProvider
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    /// <param name="httpContextAccessor">HTTP context accessor.</param>
    public HttpSessionMetadataProvider(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
    }

    /// <inheritdoc/>
    public SessionMetadata GetCurrent()
    {
        HttpContext? context = _httpContextAccessor.HttpContext;

        if (context is null)
        {
            return new SessionMetadata(null, null);
        }

        string? userAgent = context.Request.Headers[HeaderNames.UserAgent].ToString();
        string? ipAddress = context.Connection.RemoteIpAddress?.ToString();

        return new SessionMetadata(
            string.IsNullOrWhiteSpace(userAgent) ? null : Truncate(userAgent, 512),
            string.IsNullOrWhiteSpace(ipAddress) ? null : Truncate(ipAddress, 64));
    }

    private static string Truncate(string value, int maxLength)
    {
        return value.Length <= maxLength ? value : value[..maxLength];
    }
}
