using Delobytes.App.Backend.Catalog.Contracts.Events;
using Delobytes.App.Backend.Finance.Application.Interfaces;
using Delobytes.App.Backend.Finance.Application.Models;
using Delobytes.App.Backend.Finance.Application.Projection;
using Delobytes.App.Backend.Finance.Domain.Entities;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace Delobytes.App.Backend.Finance.Infrastructure.Messaging.Consumers;

/// <summary>
/// Stores the production costs Catalog resolved and recomputes the affected P&amp;L lines. The
/// store keeps the result with the latest <c>ResolvedAt</c>, so a redelivered or stale message
/// changes nothing.
/// </summary>
public class OrderLineCostsResolvedConsumer : IConsumer<OrderLineCostsResolvedEvent>
{
    private readonly IOrderLineCostStore _costs;
    private readonly PnlLineProjector _projector;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<OrderLineCostsResolvedConsumer> _logger;

    /// <param name="costs">Cost store.</param>
    /// <param name="projector">P&amp;L line projector.</param>
    /// <param name="timeProvider">Clock source.</param>
    /// <param name="logger">Logger instance.</param>
    public OrderLineCostsResolvedConsumer(
        IOrderLineCostStore costs,
        PnlLineProjector projector,
        TimeProvider timeProvider,
        ILogger<OrderLineCostsResolvedConsumer> logger)
    {
        _costs = costs;
        _projector = projector;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <inheritdoc/>
    public async Task Consume(ConsumeContext<OrderLineCostsResolvedEvent> context)
    {
        IReadOnlyList<OrderLineCostResult> results = context.Message.Results;

        if (results.Count == 0)
        {
            return;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        List<OrderLineCost> costs = new(results.Count);

        foreach (OrderLineCostResult result in results)
        {
            costs.Add(new OrderLineCost
            {
                OrderLineId = result.OrderLineId,
                Status = MapStatus(result.Status),
                ProductId = result.ProductId,
                AsOfDate = result.AsOfDate,
                Quantity = result.Quantity,
                UnitMaterialCost = result.UnitMaterialCost,
                UnitLogisticsCost = result.UnitLogisticsCost,
                UnitPackagingCost = result.UnitPackagingCost,
                UnitLaborCost = result.UnitLaborCost,
                UnitDirectCost = result.UnitDirectCost,
                UnitTotalCost = result.UnitTotalCost,
                TotalCost = result.TotalCost,
                IsComplete = result.IsComplete,
                WarningTypes = result.WarningTypes,
                ResolvedAt = result.ResolvedAt,
                CreatedAt = now,
                UpdatedAt = now,
            });
        }

        IReadOnlyList<Guid> acceptedIds = await _costs.UpsertNewerAsync(costs, context.CancellationToken);
        PnlRecomputeResult recomputeResult = await _projector.RecomputeAsync(acceptedIds, context.CancellationToken);

        if (recomputeResult.Failed > 0)
        {
            _logger.LogWarning(
                "Some P&L lines could not be recomputed. FailedCount={FailedCount}, FailedOrderLineIds={FailedOrderLineIds}",
                recomputeResult.Failed,
                recomputeResult.FailedOrderLineIds);
        }

        _logger.LogInformation(
            "Stored order line costs. ResultsCount={ResultsCount}, Accepted={Accepted}, Ignored={Ignored}, RecomputeSucceeded={RecomputeSucceeded}, RecomputeFailed={RecomputeFailed}",
            results.Count,
            acceptedIds.Count,
            results.Count - acceptedIds.Count,
            recomputeResult.Succeeded,
            recomputeResult.Failed);
    }

    private static Finance.Domain.Enums.OrderLineCostStatus MapStatus(Catalog.Contracts.Events.OrderLineCostStatus status)
    {
        return status switch
        {
            Catalog.Contracts.Events.OrderLineCostStatus.Resolved => Finance.Domain.Enums.OrderLineCostStatus.Resolved,
            Catalog.Contracts.Events.OrderLineCostStatus.ProductNotLinked => Finance.Domain.Enums.OrderLineCostStatus.ProductNotLinked,
            _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unmapped order line cost status."),
        };
    }
}
