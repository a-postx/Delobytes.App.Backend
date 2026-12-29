using Delobytes.App.Backend.Catalog.Application.Interfaces;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Application.Services.CostCalculation;
using Delobytes.App.Backend.Catalog.Contracts.Events;
using Delobytes.App.Backend.Catalog.Domain.Calculation;
using Delobytes.App.Backend.Catalog.Domain.Enums;
using Delobytes.App.Backend.Finance.Contracts.Events;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace Delobytes.App.Backend.Catalog.Infrastructure.Messaging.Consumers;

/// <summary>
/// Resolves production costs for sold order lines as of the sale date Finance registered. Finance
/// owns the sale fact, so the request arrives only after a sale exists; the answer travels back via
/// <see cref="OrderLineCostsResolvedEvent"/>.
/// </summary>
public class OrderLineSaleCostRequestedConsumer : IConsumer<OrderLineSaleCostRequestedEvent>
{
    private readonly IChannelProductRepository _channelProducts;
    private readonly ICostCalculator _costCalculator;
    private readonly IEventPublisher _eventPublisher;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<OrderLineSaleCostRequestedConsumer> _logger;

    /// <param name="channelProducts">Channel product repository.</param>
    /// <param name="costCalculator">Cost calculator.</param>
    /// <param name="eventPublisher">Event publisher.</param>
    /// <param name="timeProvider">Clock source.</param>
    /// <param name="logger">Logger instance.</param>
    public OrderLineSaleCostRequestedConsumer(
        IChannelProductRepository channelProducts,
        ICostCalculator costCalculator,
        IEventPublisher eventPublisher,
        TimeProvider timeProvider,
        ILogger<OrderLineSaleCostRequestedConsumer> logger)
    {
        _channelProducts = channelProducts;
        _costCalculator = costCalculator;
        _eventPublisher = eventPublisher;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <inheritdoc/>
    public async Task Consume(ConsumeContext<OrderLineSaleCostRequestedEvent> context)
    {
        List<SaleCostRequestLine> lines = context.Message.Lines;

        if (lines.Count == 0)
        {
            return;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();

        List<OrderLineCostResult> results = new(lines.Count);
        Dictionary<(Guid ProductId, DateOnly AsOfDate), CostBreakdown> calculations = new();

        List<Guid> channelProductIds = lines
            .Where(line => line.ChannelProductId.HasValue)
            .Select(line => line.ChannelProductId!.Value)
            .Distinct()
            .ToList();

        IReadOnlyDictionary<Guid, Guid> productIdsByChannelProduct = await _channelProducts
            .GetProductIdsByChannelProductIdsAsync(channelProductIds, context.CancellationToken);

        foreach (SaleCostRequestLine line in lines)
        {
            Guid? productId = null;

            if (line.ChannelProductId.HasValue
                && productIdsByChannelProduct.TryGetValue(line.ChannelProductId.Value, out Guid linkedProductId))
            {
                productId = linkedProductId;
            }
            else
            {
                productId = await _channelProducts.FindProductIdAsync(
                    line.ChannelId,
                    line.ExternalProductId,
                    context.CancellationToken);
            }

            if (!productId.HasValue)
            {
                results.Add(new OrderLineCostResult
                {
                    OrderLineId = line.OrderLineId,
                    Status = OrderLineCostStatus.ProductNotLinked,
                    ProductId = null,
                    AsOfDate = line.SaleDate,
                    Quantity = line.Quantity,
                    IsComplete = false,
                    WarningTypes = new List<string>(),
                    ResolvedAt = now,
                });

                continue;
            }

            (Guid ProductId, DateOnly AsOfDate) key = (productId.Value, line.SaleDate);

            if (!calculations.TryGetValue(key, out CostBreakdown? breakdown))
            {
                breakdown = await _costCalculator.CalculateAsync(
                    productId.Value,
                    line.SaleDate,
                    context.CancellationToken);

                calculations.Add(key, breakdown);
            }

            results.Add(new OrderLineCostResult
            {
                OrderLineId = line.OrderLineId,
                Status = OrderLineCostStatus.Resolved,
                ProductId = productId.Value,
                AsOfDate = line.SaleDate,
                Quantity = line.Quantity,
                UnitMaterialCost = breakdown.MaterialCost,
                UnitLogisticsCost = breakdown.LogisticsCost,
                UnitPackagingCost = breakdown.PackagingCost,
                UnitLaborCost = breakdown.LaborCost,
                UnitDirectCost = breakdown.Basis == CostBasis.DirectCost ? breakdown.DirectCost : null,
                UnitTotalCost = breakdown.TotalCost,
                TotalCost = breakdown.TotalCost * line.Quantity,
                IsComplete = breakdown.IsComplete,
                WarningTypes = breakdown.Warnings
                    .Select(warning => warning.Type.ToString())
                    .Distinct(StringComparer.Ordinal)
                    .ToList(),
                ResolvedAt = now,
            });
        }

        await _eventPublisher.PublishAsync(
            new OrderLineCostsResolvedEvent { Results = results },
            context.CancellationToken);

        _logger.LogInformation(
            "Resolved sale-date order line costs. LinesCount={LinesCount}, ProductsCalculated={ProductsCalculated}",
            results.Count,
            calculations.Count);
    }
}
