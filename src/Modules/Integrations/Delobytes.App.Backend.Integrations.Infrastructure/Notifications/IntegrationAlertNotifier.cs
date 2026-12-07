using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Contracts.Notifications;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Application.SalesChannels;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Microsoft.Extensions.Logging;

namespace Delobytes.App.Backend.Integrations.Infrastructure.Notifications;

/// <summary>
/// Enqueues the stopped-connection alert into the Notifications outbox. Missing recipient or missing
/// tenant is logged and skipped: losing the alert must not fail the job, which already records the
/// reason on its own row.
/// </summary>
public sealed class IntegrationAlertNotifier : IIntegrationAlertNotifier
{
    private readonly ITenantAlertRecipientProvider _recipients;
    private readonly IEmailOutbox _outbox;
    private readonly ITenantContext _tenantContext;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<IntegrationAlertNotifier> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="IntegrationAlertNotifier"/> class.
    /// </summary>
    /// <param name="recipients">Tenant alert recipient resolver.</param>
    /// <param name="outbox">Email outbox.</param>
    /// <param name="tenantContext">Current tenant context.</param>
    /// <param name="timeProvider">Clock source.</param>
    /// <param name="logger">Logger instance.</param>
    public IntegrationAlertNotifier(
        ITenantAlertRecipientProvider recipients,
        IEmailOutbox outbox,
        ITenantContext tenantContext,
        TimeProvider timeProvider,
        ILogger<IntegrationAlertNotifier> logger)
    {
        _recipients = recipients;
        _outbox = outbox;
        _tenantContext = tenantContext;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <inheritdoc/>
    public async Task NotifyConnectionStoppedAsync(
        Connection connection,
        ChannelAuthorizationFailure failure,
        string jobType,
        string reason,
        CancellationToken cancellationToken)
    {
        Guid? tenantId = _tenantContext.TenantId;

        if (tenantId == null)
        {
            _logger.LogWarning(
                "Cannot send the stopped-connection alert for connection {ConnectionId}: no tenant in context.",
                connection.Id);

            return;
        }

        string? recipient = await _recipients.GetAlertRecipientAsync(tenantId.Value, cancellationToken);

        if (string.IsNullOrWhiteSpace(recipient))
        {
            _logger.LogWarning(
                "Cannot send the stopped-connection alert for connection {ConnectionId}: the tenant has no contact or administrator email.",
                connection.Id);

            return;
        }

        string channel = connection.SystemChannelTemplate?.Code ?? "канал";
        string subject = failure switch
        {
            ChannelAuthorizationFailure.Expired => "Ozon: срок действия API-ключа истёк — импорт остановлен",
            ChannelAuthorizationFailure.Invalid => "Ozon: API-ключ отклонён — импорт остановлен",
            _ => "Ozon: импорт остановлен",
        };

        string body =
            $"Подключение «{connection.Name}» остановлено.\n\n" +
            $"{reason}\n\n" +
            $"Задача: {jobType}, канал: {channel}.\n\n" +
            "Чтобы возобновить импорт, выпустите новый API-ключ в кабинете Ozon, обновите подключение и включите его снова.";

        string dedupeKey = $"integration-auth:{connection.Id:N}:{failure}:{_timeProvider.GetUtcNow():yyyyMMdd}";

        EmailRequest request = new EmailRequest
        {
            Purpose = EmailPurpose.TenantAlert,
            ToEmail = recipient,
            Data = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["alertSubject"] = subject,
                ["alertBody"] = body,
            },
            DedupeKey = dedupeKey,
        };

        await _outbox.EnqueueAsync(request, cancellationToken);
    }
}
