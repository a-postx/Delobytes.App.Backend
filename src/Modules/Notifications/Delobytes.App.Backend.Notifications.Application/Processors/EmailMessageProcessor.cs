using System.Text.Json;
using Delobytes.App.Backend.Contracts.Observability;
using Delobytes.App.Backend.Notifications.Application.Interfaces;
using Delobytes.App.Backend.Notifications.Application.Options;
using Delobytes.App.Backend.Notifications.Application.Templates;
using Delobytes.App.Backend.Notifications.Domain;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Delobytes.App.Backend.Notifications.Application.Processors;

/// <summary>
/// One dispatcher pass: claims a batch, renders and sends each message, records the outcome.
/// Rendering and sending happen outside any transaction; the claim is committed before any HTTP call.
/// </summary>
public sealed class EmailMessageProcessor
{
    private readonly IEmailMessageRepository _repository;
    private readonly IEmailSender _sender;
    private readonly EmailRenderer _renderer;
    private readonly TimeProvider _timeProvider;
    private readonly NotificationsOptions _options;
    private readonly ILogger<EmailMessageProcessor> _logger;

    public EmailMessageProcessor(
        IEmailMessageRepository repository,
        IEmailSender sender,
        EmailRenderer renderer,
        TimeProvider timeProvider,
        IOptions<NotificationsOptions> options,
        ILogger<EmailMessageProcessor> logger)
    {
        _repository = repository;
        _sender = sender;
        _renderer = renderer;
        _timeProvider = timeProvider;
        _options = options.Value;
        _logger = logger;
    }

    /// <summary>
    /// Runs one dispatch pass and returns the number of messages attempted.
    /// </summary>
    /// <returns>The number of messages processed.</returns>
    public async Task<int> ProcessOnceAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        TimeSpan stuckTimeout = TimeSpan.FromMinutes(_options.Dispatch.StuckSendingMinutes);

        int pending = await _repository.CountPendingAsync(cancellationToken);
        DelobytesMetrics.ReportEmailOutboxPending(pending);

        IReadOnlyList<EmailMessage> batch = await _repository.ClaimBatchAsync(
            _options.Dispatch.BatchSize, now, stuckTimeout, cancellationToken);

        if (batch.Count == 0)
        {
            return 0;
        }

        foreach (EmailMessage message in batch)
        {
            EmailTemplateModel model = BuildModel(message);

            if (!_renderer.TryRender(message.Purpose, model, out RenderedEmailMessage? rendered))
            {
                _logger.LogWarning(
                    "Email message {EmailMessageId} has no template for purpose {Purpose}; marking failed.",
                    message.Id,
                    message.Purpose);

                DelobytesMetrics.RecordEmailProcessed(message.Purpose.ToString(), "failed");
                message.Status = EmailMessageStatus.Failed;
                message.LastError = $"Unknown template for purpose '{message.Purpose}'.";
                continue;
            }

            rendered.ToEmail = message.ToEmail;

            try
            {
                EmailSendResult result = await _sender.SendAsync(rendered, cancellationToken);

                if (result.Accepted)
                {
                    DelobytesMetrics.RecordEmailProcessed(message.Purpose.ToString(), "sent");
                    message.Status = EmailMessageStatus.Sent;
                    message.SentAt = now;
                    message.ProviderMessageId = result.ProviderMessageId;
                    message.LastError = null;
                    _logger.LogInformation(
                        "Email message {EmailMessageId} ({DedupeKey}, {Purpose}, attempt {AttemptCount}) sent.",
                        message.Id,
                        message.DedupeKey,
                        message.Purpose,
                        message.AttemptCount);
                }
                else
                {
                    DelobytesMetrics.RecordEmailProcessed(message.Purpose.ToString(), "failed");
                    RecordFailure(message, result.Error, now);
                    _logger.LogError(
                        "Email message {EmailMessageId} ({DedupeKey}, {Purpose}, attempt {AttemptCount}) rejected: {Error}",
                        message.Id,
                        message.DedupeKey,
                        message.Purpose,
                        message.AttemptCount,
                        result.Error);
                }
            }
            catch (Exception ex)
            {
                DelobytesMetrics.RecordEmailProcessed(message.Purpose.ToString(), "failed");
                RecordFailure(message, ex.Message, now);
                _logger.LogError(
                    ex,
                    "Email message {EmailMessageId} ({DedupeKey}, {Purpose}, attempt {AttemptCount}) failed to send.",
                    message.Id,
                    message.DedupeKey,
                    message.Purpose,
                    message.AttemptCount);
            }
        }

        await _repository.SaveChangesAsync(cancellationToken);

        return batch.Count;
    }

    private EmailTemplateModel BuildModel(EmailMessage message)
    {
        return new EmailTemplateModel
        {
            DisplayName = message.ToName ?? message.ToEmail,
            Token = ReadToken(message.TemplateData),
            FrontendBaseUrl = ResolveFrontendBaseUrl(message),
            AlertSubject = ReadString(message.TemplateData, "alertSubject"),
            AlertBody = ReadString(message.TemplateData, "alertBody"),
        };
    }

    private string ResolveFrontendBaseUrl(EmailMessage message)
    {
        // A per-message override wins so a tenant with its own frontend keeps working; the
        // configured default keeps the link absolute when the caller sends no override.
        if (message.TemplateData.RootElement.TryGetProperty("frontendBaseUrl", out JsonElement baseUrl))
        {
            string? overrideUrl = baseUrl.GetString();

            if (!string.IsNullOrWhiteSpace(overrideUrl))
            {
                return overrideUrl;
            }
        }

        return _options.Links.FrontendBaseUrl;
    }

    private static string ReadToken(JsonDocument data)
    {
        return ReadString(data, "token") ?? string.Empty;
    }

    private static string? ReadString(JsonDocument data, string propertyName)
    {
        if (data.RootElement.TryGetProperty(propertyName, out JsonElement element))
        {
            return element.GetString();
        }

        return null;
    }

    private void RecordFailure(EmailMessage message, string? error, DateTimeOffset now)
    {
        message.LastError = error is null ? null : Truncate(error, 1000);

        // AttemptCount was already incremented by ClaimBatchAsync. The backoff in the TZ is
        // 2^AttemptCount minutes (2, 4, 8, 16) and a message is parked as Failed once it
        // reaches MaxAttempts, so only the claim increments the counter.
        if (message.AttemptCount >= _options.Dispatch.MaxAttempts)
        {
            message.Status = EmailMessageStatus.Failed;
        }
        else
        {
            message.Status = EmailMessageStatus.Pending;
            long backoffMinutes = (long)Math.Pow(2, message.AttemptCount);
            message.NextAttemptAt = now.AddMinutes(backoffMinutes);
        }
    }

    private static string Truncate(string value, int maxLength)
    {
        return value.Length <= maxLength ? value : value[..maxLength];
    }
}
