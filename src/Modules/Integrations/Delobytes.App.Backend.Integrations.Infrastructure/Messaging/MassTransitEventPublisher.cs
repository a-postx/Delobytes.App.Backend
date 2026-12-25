using Delobytes.App.Backend.Integrations.Application.Interfaces;
using MassTransit;

namespace Delobytes.App.Backend.Integrations.Infrastructure.Messaging;

/// <summary>
/// MassTransit-based implementation of IEventPublisher.
/// </summary>
public class MassTransitEventPublisher : IEventPublisher
{
    private readonly IPublishEndpoint _publishEndpoint;

    /// <param name="publishEndpoint">MassTransit publish endpoint.</param>
    public MassTransitEventPublisher(IPublishEndpoint publishEndpoint)
    {
        _publishEndpoint = publishEndpoint;
    }

    /// <inheritdoc/>
    public async Task PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken) where TEvent : class
    {
        await _publishEndpoint.Publish(@event, cancellationToken);
    }
}
