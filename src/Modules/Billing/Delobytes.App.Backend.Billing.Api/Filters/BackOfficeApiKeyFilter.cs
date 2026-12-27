using System.Security.Cryptography;
using System.Text;
using Delobytes.App.Backend.Billing.Application.Options;
using Delobytes.App.Backend.Contracts.Errors;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;

namespace Delobytes.App.Backend.Billing.Api.Filters;

/// <summary>
/// Protects back-office billing endpoints with the shared <c>X-BackOffice-Key</c> header.
/// An empty configured key disables the endpoints entirely.
/// </summary>
public sealed class BackOfficeApiKeyFilter : IAuthorizationFilter
{
    private const string HeaderName = "X-BackOffice-Key";

    private readonly BillingOptions _options;

    public BackOfficeApiKeyFilter(IOptions<BillingOptions> options)
    {
        _options = options.Value;
    }

    /// <inheritdoc/>
    public void OnAuthorization(AuthorizationFilterContext context)
    {
        string? configuredKey = _options.BackOfficeApiKey;

        if (string.IsNullOrWhiteSpace(configuredKey))
        {
            context.Result = new ObjectResult(ErrorResponse.FromCode(ErrorCodes.Common.Unauthorized))
            {
                StatusCode = StatusCodes.Status401Unauthorized,
            };
            return;
        }

        string actualKey = context.HttpContext.Request.Headers[HeaderName].ToString();
        byte[] expectedBytes = Encoding.UTF8.GetBytes(configuredKey);
        byte[] actualBytes = Encoding.UTF8.GetBytes(actualKey);

        if (actualBytes.Length != expectedBytes.Length
            || !CryptographicOperations.FixedTimeEquals(actualBytes, expectedBytes))
        {
            context.Result = new ObjectResult(ErrorResponse.FromCode(ErrorCodes.Common.Unauthorized))
            {
                StatusCode = StatusCodes.Status401Unauthorized,
            };
        }
    }
}
