using Delobytes.App.Backend.Catalog.Application.Interfaces;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Contracts.Events;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Integrations.Contracts.Events;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Delobytes.App.Backend.Catalog.Infrastructure.Messaging.Consumers;

/// <summary>
/// Creates the Catalog.Channel for a connection provisioned by Integrations.
/// </summary>
/// <remarks>
/// The channel identifier arrives in the event: Integrations mints it before the row exists, so this
/// consumer needs no synchronous call back into Integrations and never has to report an identifier.
/// The row is inserted with that exact identifier, which makes redelivery idempotent — an existing
/// row is simply confirmed again, and that confirmation is what heals a lost reply.
/// </remarks>
public class ConnectionProvisioningStartedConsumer : IConsumer<ConnectionProvisioningStartedEvent>
{
    private const string UniqueViolationSqlState = "23505";

    private readonly IChannelRepository _channelRepository;
    private readonly IEventPublisher _eventPublisher;
    private readonly ILogger<ConnectionProvisioningStartedConsumer> _logger;

    public ConnectionProvisioningStartedConsumer(
        IChannelRepository channelRepository,
        IEventPublisher eventPublisher,
        ILogger<ConnectionProvisioningStartedConsumer> logger)
    {
        _channelRepository = channelRepository;
        _eventPublisher = eventPublisher;
        _logger = logger;
    }

    public async Task Consume(ConsumeContext<ConnectionProvisioningStartedEvent> context)
    {
        ConnectionProvisioningStartedEvent message = context.Message;

        Channel? channel = await _channelRepository.GetByIdAsync(message.ChannelId, context.CancellationToken);

        if (channel is null)
        {
            _channelRepository.Add(new Channel
            {
                Id = message.ChannelId,
                SystemChannelTemplateId = message.SystemChannelTemplateId,
                Code = message.TemplateCode,
                Name = message.ChannelName,
                IsCustom = false,
                IsActive = true,
                CreatedAt = DateTimeOffset.UtcNow,
            });

            try
            {
                await _channelRepository.SaveChangesAsync(context.CancellationToken);
            }
            catch (Exception ex) when (IsWriteConflict(ex))
            {
                // Either a concurrent delivery inserted the same identifier (then this message is
                // already satisfied) or the tenant already has a channel for this template under a
                // different identifier. In both cases confirming now could activate a connection
                // whose channel does not exist, so the reconciler is left to retry with a fresh
                // context: by then the real row is visible and the duplicate ages into Failed.
                _logger.LogWarning(
                    ex,
                    "Channel {ChannelId} for template {TemplateCode} was not created on this delivery; " +
                    "the provisioning reconciler will retry.",
                    message.ChannelId,
                    message.TemplateCode);

                return;
            }
        }

        await _eventPublisher.PublishAsync(
            new ChannelProvisionedEvent { ChannelId = message.ChannelId },
            context.CancellationToken);
    }

    private static bool IsWriteConflict(Exception exception)
    {
        return exception is AppException
            || exception is DbUpdateException { InnerException: PostgresException { SqlState: UniqueViolationSqlState } }
            || exception is PostgresException { SqlState: UniqueViolationSqlState };
    }
}
