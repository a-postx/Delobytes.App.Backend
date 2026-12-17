using Delobytes.App.Backend.Catalog.Contracts.Events;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Contracts.Events;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Domain.Enums;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace Delobytes.App.Backend.Integrations.Infrastructure.Messaging.Consumers;

/// <summary>
/// Activates a connection once Catalog confirms its channel exists, then lets the existing schedule
/// provisioner start synchronization.
/// </summary>
public class ChannelProvisionedConsumer : IConsumer<ChannelProvisionedEvent>
{
    private readonly IConnectionRepository _connectionRepository;
    private readonly IEventPublisher _eventPublisher;
    private readonly ILogger<ChannelProvisionedConsumer> _logger;
    private readonly TimeProvider _timeProvider;

    public ChannelProvisionedConsumer(
        IConnectionRepository connectionRepository,
        IEventPublisher eventPublisher,
        ILogger<ChannelProvisionedConsumer> logger,
        TimeProvider timeProvider)
    {
        _connectionRepository = connectionRepository;
        _eventPublisher = eventPublisher;
        _logger = logger;
        _timeProvider = timeProvider;
    }

    public async Task Consume(ConsumeContext<ChannelProvisionedEvent> context)
    {
        Connection? connection = await _connectionRepository
            .FindByChannelIdAsync(context.Message.ChannelId, context.CancellationToken);

        if (connection is null)
        {
            _logger.LogWarning(
                "ChannelProvisionedEvent for channel {ChannelId} has no connection in this tenant; ignoring.",
                context.Message.ChannelId);

            return;
        }

        if (connection.Status == ConnectionStatus.Provisioning)
        {
            connection.Status = ConnectionStatus.Active;
            connection.UpdatedAt = _timeProvider.GetUtcNow();

            await _connectionRepository.SaveChangesAsync(context.CancellationToken);
        }

        // Published on every confirmation, not only on the transition: the schedule provisioner is
        // idempotent, and a redelivered confirmation repairs a connection whose schedules were lost.
        await _eventPublisher.PublishAsync(
            new ConnectionCreatedEvent
            {
                ConnectionId = connection.Id,
                ChannelId = connection.ChannelId,
                SystemChannelTemplateId = connection.SystemChannelTemplateId,
            },
            context.CancellationToken);
    }
}
