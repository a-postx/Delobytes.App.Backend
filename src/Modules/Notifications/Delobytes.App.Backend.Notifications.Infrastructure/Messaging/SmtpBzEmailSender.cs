using System.Net.Http.Headers;
using System.Text.Json;
using Delobytes.App.Backend.Notifications.Application.Interfaces;
using Delobytes.App.Backend.Notifications.Application.Options;
using Delobytes.App.Backend.Notifications.Application.Templates;
using Microsoft.Extensions.Options;

namespace Delobytes.App.Backend.Notifications.Infrastructure.Messaging;

/// <summary>
/// Posts a rendered message to the SMTP.BZ HTTP API v1. No resilience handler: retries are the
/// dispatcher's job, and an HTTP-level retry doubles the chance of a duplicate send.
/// </summary>
public sealed class SmtpBzEmailSender : IEmailSender
{
    private static readonly string[] ProviderIdKeys = { "id", "message_id", "messageId" };

    private readonly HttpClient _httpClient;
    private readonly NotificationsOptions _options;
    private readonly string _mailerApiKey;

    /// <summary>
    /// Initializes a new instance of the <see cref="SmtpBzEmailSender"/> class.
    /// </summary>
    public SmtpBzEmailSender(HttpClient httpClient, IOptions<NotificationsOptions> options, string mailerApiKey)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _mailerApiKey = mailerApiKey;
    }

    /// <inheritdoc/>
    public async Task<EmailSendResult> SendAsync(RenderedEmailMessage message, CancellationToken cancellationToken)
    {
        using MultipartFormDataContent form = new MultipartFormDataContent
        {
            { new StringContent(_options.Sender.FromEmail), "from" },
            { new StringContent(_options.Sender.FromName), "name" },
            { new StringContent(message.Subject), "subject" },
            { new StringContent(message.ToEmail), "to" },
            { new StringContent(message.Html), "html" },
        };

        if (!string.IsNullOrWhiteSpace(message.Text))
        {
            form.Add(new StringContent(message.Text), "text");
        }

        // The tag lets SMTP.BZ log queries filter by message family.
        form.Add(new StringContent(message.Tag), "tag");

        using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, "smtp/send")
        {
            Content = form,
        };

        request.Headers.Authorization = new AuthenticationHeaderValue(_mailerApiKey);

        using HttpResponseMessage response = await _httpClient.SendAsync(request, cancellationToken);

        string body = await response.Content.ReadAsStringAsync(cancellationToken);

        if (response.IsSuccessStatusCode)
        {
            return new EmailSendResult(true, TryReadProviderMessageId(body), null);
        }

        if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
        {
            // Do not echo the provider body: it may contain the API key.
            return new EmailSendResult(false, null, "smtp.bz: unauthorized");
        }

        return new EmailSendResult(false, null, Truncate(body, 1000));
    }

    private static string? TryReadProviderMessageId(string body)
    {
        if (string.IsNullOrWhiteSpace(body) || !body.TrimStart().StartsWith('{'))
        {
            return null;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(body);

            foreach (string key in ProviderIdKeys)
            {
                if (document.RootElement.TryGetProperty(key, out JsonElement value))
                {
                    return value.GetString();
                }
            }
        }
        catch (JsonException)
        {
            return null;
        }

        return null;
    }

    private static string Truncate(string value, int maxLength)
    {
        return value.Length <= maxLength ? value : value[..maxLength];
    }
}
