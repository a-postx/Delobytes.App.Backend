using System.Text.Json;

namespace Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.Ozon;

/// <summary>
/// The error envelope Ozon returns for a rejected request: <c>{"code": 7, "message": "..."}</c>.
/// The HTTP status alone is ambiguous (403 covers an expired key, a revoked key, a missing role and
/// an IP restriction), so the code and the message are the only reliable discriminator.
/// </summary>
internal sealed record OzonApiError(int? Code, string? Message)
{
    /// <summary>
    /// Parses the error envelope, tolerating an empty or non-JSON body.
    /// </summary>
    /// <param name="body">Response body.</param>
    /// <returns>The parsed error, or null when the body carries neither a code nor a message.</returns>
    public static OzonApiError? TryParse(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(body);

            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            int? code = null;
            string? message = null;

            if (document.RootElement.TryGetProperty("code", out JsonElement codeElement)
                && codeElement.ValueKind == JsonValueKind.Number
                && codeElement.TryGetInt32(out int parsedCode))
            {
                code = parsedCode;
            }

            if (document.RootElement.TryGetProperty("message", out JsonElement messageElement)
                && messageElement.ValueKind == JsonValueKind.String)
            {
                message = messageElement.GetString();
            }

            return code is null && string.IsNullOrWhiteSpace(message)
                ? null
                : new OzonApiError(code, message);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
