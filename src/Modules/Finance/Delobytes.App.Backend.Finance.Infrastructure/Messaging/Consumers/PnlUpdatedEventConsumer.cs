using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Finance.Contracts.Events;
using Delobytes.App.Backend.Finance.Infrastructure.Aggregation;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace Delobytes.App.Backend.Finance.Infrastructure.Messaging.Consumers;

/// <summary>
/// Consumes the P&amp;L update notification and hands the tenant's date range to the aggregate
/// rebuild queue. The consumer itself does no database work, so the line recompute that published
/// the event is not blocked by the aggregate rebuild.
/// </summary>
public class PnlUpdatedEventConsumer : IConsumer<PnlUpdatedEvent>
{
    private readonly PnlAggregateRebuildQueue _queue;
    private readonly ITenantContext _tenantContext;
    private readonly ILogger<PnlUpdatedEventConsumer> _logger;

    /// <param name="queue">Queue of aggregate rebuild tasks.</param>
    /// <param name="tenantContext">Tenant context propagated from the message headers.</param>
    /// <param name="logger">Logger instance.</param>
    public PnlUpdatedEventConsumer(
        PnlAggregateRebuildQueue queue,
        ITenantContext tenantContext,
        ILogger<PnlUpdatedEventConsumer> logger)
    {
        _queue = queue;
        _tenantContext = tenantContext;
        _logger = logger;
    }

    /// <inheritdoc/>
    public Task Consume(ConsumeContext<PnlUpdatedEvent> context)
    {
        PnlUpdatedEvent message = context.Message;

        if (message.From > message.To)
        {
            _logger.LogWarning(
                "Ignored P&L update with an empty date range. From={From}, To={To}",
                message.From,
                message.To);
            return Task.CompletedTask;
        }

        Guid tenantId = _tenantContext.TenantId
            ?? throw new InvalidOperationException("Tenant is not resolved for the P&L update event.");

        _queue.Enqueue(tenantId, message.From, message.To);

        _logger.LogInformation(
            "Queued P&L aggregate rebuild. TenantId={TenantId}, From={From}, To={To}, OccurredAt={OccurredAt}",
            tenantId,
            message.From,
            message.To,
            message.OccurredAt);

        return Task.CompletedTask;
    }
}
