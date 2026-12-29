using Delobytes.App.Backend.Finance.Application.Interfaces;
using Delobytes.App.Backend.Finance.Application.Models;
using Delobytes.App.Backend.Finance.Contracts.Events;
using Delobytes.App.Backend.Finance.Domain.Entities;
using Delobytes.App.Backend.Finance.Domain.Enums;

namespace Delobytes.App.Backend.Finance.Application.Projection;

/// <summary>
/// Requests production costs for sold order lines as of their sale date. Finance is the owner of the
/// sale fact, so it decides when a cost is needed and publishes the request for Catalog.
/// </summary>
public class SaleCostRequestPublisher
{
    private const int ChunkSize = 500;

    private readonly IPnlLineStore _lines;
    private readonly IOrderLineRefStore _orderLineRefs;
    private readonly IOrderLineCostStore _costs;
    private readonly IEventPublisher _eventPublisher;

    /// <param name="lines">P&amp;L line store.</param>
    /// <param name="orderLineRefs">Order line projections with attribution and product keys.</param>
    /// <param name="costs">Current cost facts.</param>
    /// <param name="eventPublisher">Event publisher.</param>
    public SaleCostRequestPublisher(
        IPnlLineStore lines,
        IOrderLineRefStore orderLineRefs,
        IOrderLineCostStore costs,
        IEventPublisher eventPublisher)
    {
        _lines = lines;
        _orderLineRefs = orderLineRefs;
        _costs = costs;
        _eventPublisher = eventPublisher;
    }

    /// <summary>
    /// Publishes cost requests for the affected lines that have a sale. When <paramref name="force"/>
    /// is false, a complete cost fact already resolved for the same sale date and product is skipped.
    /// </summary>
    /// <returns>The number of request lines published.</returns>
    public async Task<int> PublishAsync(
        IReadOnlyCollection<Guid> orderLineIds,
        bool force,
        CancellationToken cancellationToken)
    {
        List<Guid> ids = orderLineIds.Distinct().ToList();

        if (ids.Count == 0)
        {
            return 0;
        }

        int published = 0;

        for (int offset = 0; offset < ids.Count; offset += ChunkSize)
        {
            List<Guid> chunk = ids.GetRange(offset, Math.Min(ChunkSize, ids.Count - offset));

            published += await PublishChunkAsync(chunk, force, cancellationToken);
        }

        return published;
    }

    private async Task<int> PublishChunkAsync(
        List<Guid> ids,
        bool force,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<PnlLineSaleFact> lines = await _lines.LoadSaleFactsAsync(ids, cancellationToken);

        List<PnlLineSaleFact> soldLines = lines
            .Where(line => line.SaleDate.HasValue)
            .ToList();

        if (soldLines.Count == 0)
        {
            return 0;
        }

        List<Guid> soldIds = soldLines.Select(line => line.OrderLineId).ToList();

        IReadOnlyList<OrderLineRef> refs = await _orderLineRefs.LoadAsync(soldIds, cancellationToken);
        Dictionary<Guid, OrderLineRef> refsById = refs.ToDictionary(reference => reference.OrderLineId);

        IReadOnlyList<OrderLineCost> costs = await _costs.LoadAsync(soldIds, cancellationToken);
        Dictionary<Guid, OrderLineCost> costsById = costs.ToDictionary(cost => cost.OrderLineId);

        List<SaleCostRequestLine> requests = new();

        foreach (PnlLineSaleFact line in soldLines)
        {
            if (!refsById.TryGetValue(line.OrderLineId, out OrderLineRef? reference))
            {
                continue;
            }

            int soldUnits = Math.Max(0, reference.Quantity - line.ReturnedQuantity);

            if (soldUnits <= 0)
            {
                continue;
            }

            DateOnly saleDate = line.SaleDate!.Value;

            if (!force
                && costsById.TryGetValue(line.OrderLineId, out OrderLineCost? existing)
                && IsCurrentCost(existing, saleDate, reference.ProductId))
            {
                continue;
            }

            requests.Add(new SaleCostRequestLine
            {
                OrderLineId = line.OrderLineId,
                ChannelId = reference.ChannelId,
                ExternalProductId = reference.ExternalProductId,
                ChannelProductId = reference.ChannelProductId,
                Quantity = reference.Quantity,
                SaleDate = saleDate,
            });
        }

        int published = 0;

        for (int offset = 0; offset < requests.Count; offset += ChunkSize)
        {
            List<SaleCostRequestLine> eventLines =
                requests.GetRange(offset, Math.Min(ChunkSize, requests.Count - offset));

            await _eventPublisher.PublishAsync(
                new OrderLineSaleCostRequestedEvent { Lines = eventLines },
                cancellationToken);

            published += eventLines.Count;
        }

        return published;
    }

    private static bool IsCurrentCost(OrderLineCost cost, DateOnly saleDate, Guid? productId)
    {
        return cost.AsOfDate == saleDate
            && cost.Status == OrderLineCostStatus.Resolved
            && cost.IsComplete
            && (!productId.HasValue || cost.ProductId == productId);
    }
}
