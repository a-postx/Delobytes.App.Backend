using Delobytes.App.Backend.Finance.Application.Interfaces;
using Delobytes.App.Backend.Finance.Application.Models;
using Delobytes.App.Backend.Finance.Application.Projection;
using Delobytes.App.Backend.Finance.Domain.Entities;
using Delobytes.App.Backend.Sales.Contracts.Events;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace Delobytes.App.Backend.Finance.Infrastructure.Messaging.Consumers;

/// <summary>
/// Maintains the Finance-side order line projection from Sales change events and recomputes the
/// affected P&amp;L lines. The upsert is keyed by the order line identifier, so a redelivered event
/// changes nothing and the recompute is idempotent by construction.
/// </summary>
public class OrderLinesChangedConsumer : IConsumer<OrderLinesChangedEvent>
{
    private readonly IOrderLineRefStore _orderLineRefs;
    private readonly PnlLineProjector _projector;
    private readonly SaleCostRequestPublisher _saleCostRequests;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<OrderLinesChangedConsumer> _logger;

    /// <param name="orderLineRefs">Order line projection store.</param>
    /// <param name="projector">P&amp;L line projector.</param>
    /// <param name="saleCostRequests">Publisher of sale-date cost requests.</param>
    /// <param name="timeProvider">Clock source.</param>
    /// <param name="logger">Logger instance.</param>
    public OrderLinesChangedConsumer(
        IOrderLineRefStore orderLineRefs,
        PnlLineProjector projector,
        SaleCostRequestPublisher saleCostRequests,
        TimeProvider timeProvider,
        ILogger<OrderLinesChangedConsumer> logger)
    {
        _orderLineRefs = orderLineRefs;
        _projector = projector;
        _saleCostRequests = saleCostRequests;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <inheritdoc/>
    public async Task Consume(ConsumeContext<OrderLinesChangedEvent> context)
    {
        IReadOnlyList<ChangedOrderLine> lines = context.Message.Lines;

        if (lines.Count == 0)
        {
            return;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();

        List<OrderLineRef> refs = new(lines.Count);
        List<Guid> lineIds = new(lines.Count);
        List<Guid> costRelevantLineIds = new();

        foreach (ChangedOrderLine line in lines)
        {
            refs.Add(new OrderLineRef
            {
                OrderLineId = line.OrderLineId,
                OrderId = line.OrderId,
                ChannelId = line.ChannelId,
                ExternalOrderId = line.ExternalOrderId,
                ExternalLineId = line.ExternalLineId,
                ExternalProductId = line.ExternalProductId,
                ChannelProductId = line.ChannelProductId,
                ProductId = line.ProductId,
                Quantity = line.Quantity,
                OrderDate = line.OrderDate,
                Currency = line.Currency,
                IsCancelled = line.IsCancelled,
                UpdatedAt = now,
            });

            lineIds.Add(line.OrderLineId);

            if (line.IsNew || line.CostRelevantChange)
            {
                costRelevantLineIds.Add(line.OrderLineId);
            }
        }

        await _orderLineRefs.UpsertAsync(refs, context.CancellationToken);

        PnlRecomputeResult result = await _projector.RecomputeAsync(lineIds, context.CancellationToken);

        int costRequests = await _saleCostRequests.PublishAsync(
            costRelevantLineIds,
            force: false,
            context.CancellationToken);

        if (result.Failed > 0)
        {
            _logger.LogWarning(
                "Some P&L lines could not be recomputed. FailedCount={FailedCount}, FailedOrderLineIds={FailedOrderLineIds}",
                result.Failed,
                result.FailedOrderLineIds);
        }

        _logger.LogInformation(
            "Upserted order line refs and recomputed P&L lines. LinesCount={LinesCount}, Succeeded={Succeeded}, Failed={Failed}, CostRequests={CostRequests}",
            lines.Count,
            result.Succeeded,
            result.Failed,
            costRequests);
    }
}
