using Delobytes.App.Backend.Finance.Application.Commands;
using Delobytes.App.Backend.Finance.Application.Projection;
using Delobytes.App.Backend.Finance.Contracts.Events;
using Delobytes.App.Backend.Finance.Domain.Entities;
using Delobytes.App.Backend.Finance.Domain.Enums;
using Delobytes.App.Backend.Tests.Application.Finance.Fakes;
using Delobytes.Testing;
using FluentAssertions;
using FluentValidation;

namespace Delobytes.App.Backend.Tests.Application.Finance;

public class SaleCostRequestPublisherTests
{
    private static readonly DateOnly SaleDate = new DateOnly(2026, 8, 5);

    [Fact]
    public async Task PublishAsync_SoldLine_PublishesRequestOnSaleDate()
    {
        Guid orderLineId = Guid.NewGuid();
        Guid channelProductId = Guid.NewGuid();
        Guid productId = Guid.NewGuid();
        InMemoryPnlLineStore lines = new InMemoryPnlLineStore();
        InMemoryOrderLineRefStore refs = new InMemoryOrderLineRefStore();
        InMemoryOrderLineCostStore costs = new InMemoryOrderLineCostStore();
        RecordingFinanceEventPublisher publisher = new RecordingFinanceEventPublisher();

        lines.Lines[orderLineId] = new PnlLine
        {
            OrderLineId = orderLineId,
            SaleDate = SaleDate,
            ReturnedQuantity = 0,
        };

        refs.Refs[orderLineId] = new OrderLineRef
        {
            OrderLineId = orderLineId,
            ChannelId = Guid.NewGuid(),
            ExternalProductId = "sku-1",
            ChannelProductId = channelProductId,
            ProductId = productId,
            Quantity = 2,
        };

        SaleCostRequestPublisher sut = new SaleCostRequestPublisher(lines, refs, costs, publisher);

        int published = await sut.PublishAsync(new[] { orderLineId }, force: false, CancellationToken.None);

        published.Should().Be(1);
        OrderLineSaleCostRequestedEvent request = publisher.Events
            .OfType<OrderLineSaleCostRequestedEvent>()
            .Should().ContainSingle().Subject;
        request.Lines.Should().ContainSingle();
        request.Lines[0].OrderLineId.Should().Be(orderLineId);
        request.Lines[0].ChannelId.Should().Be(refs.Refs[orderLineId].ChannelId);
        request.Lines[0].ExternalProductId.Should().Be("sku-1");
        request.Lines[0].ChannelProductId.Should().Be(channelProductId);
        request.Lines[0].Quantity.Should().Be(2);
        request.Lines[0].SaleDate.Should().Be(SaleDate);
    }

    [Fact]
    public async Task PublishAsync_LineWithoutSaleOrFullyReturned_SkipsRequest()
    {
        Guid noSaleId = Guid.NewGuid();
        Guid returnedId = Guid.NewGuid();
        InMemoryPnlLineStore lines = new InMemoryPnlLineStore();
        InMemoryOrderLineRefStore refs = new InMemoryOrderLineRefStore();
        InMemoryOrderLineCostStore costs = new InMemoryOrderLineCostStore();
        RecordingFinanceEventPublisher publisher = new RecordingFinanceEventPublisher();

        lines.Lines[noSaleId] = new PnlLine { OrderLineId = noSaleId, SaleDate = null };
        refs.Refs[noSaleId] = new OrderLineRef { OrderLineId = noSaleId, Quantity = 1 };

        lines.Lines[returnedId] = new PnlLine { OrderLineId = returnedId, SaleDate = SaleDate, ReturnedQuantity = 1 };
        refs.Refs[returnedId] = new OrderLineRef { OrderLineId = returnedId, Quantity = 1 };

        SaleCostRequestPublisher sut = new SaleCostRequestPublisher(lines, refs, costs, publisher);

        int published = await sut.PublishAsync(new[] { noSaleId, returnedId }, force: false, CancellationToken.None);

        published.Should().Be(0);
        publisher.Events.OfType<OrderLineSaleCostRequestedEvent>().Should().BeEmpty();
    }

    [Fact]
    public async Task PublishAsync_CompleteCostForSameSaleDate_IsSkippedUnlessForced()
    {
        Guid orderLineId = Guid.NewGuid();
        Guid productId = Guid.NewGuid();
        InMemoryPnlLineStore lines = new InMemoryPnlLineStore();
        InMemoryOrderLineRefStore refs = new InMemoryOrderLineRefStore();
        InMemoryOrderLineCostStore costs = new InMemoryOrderLineCostStore();
        RecordingFinanceEventPublisher publisher = new RecordingFinanceEventPublisher();

        lines.Lines[orderLineId] = new PnlLine { OrderLineId = orderLineId, SaleDate = SaleDate };
        refs.Refs[orderLineId] = new OrderLineRef
        {
            OrderLineId = orderLineId,
            ExternalProductId = "sku-1",
            ProductId = productId,
            Quantity = 1,
        };
        costs.Costs[orderLineId] = new OrderLineCost
        {
            OrderLineId = orderLineId,
            AsOfDate = SaleDate,
            Status = OrderLineCostStatus.Resolved,
            IsComplete = true,
            ProductId = productId,
        };

        SaleCostRequestPublisher sut = new SaleCostRequestPublisher(lines, refs, costs, publisher);

        int skipped = await sut.PublishAsync(new[] { orderLineId }, force: false, CancellationToken.None);
        int forced = await sut.PublishAsync(new[] { orderLineId }, force: true, CancellationToken.None);

        skipped.Should().Be(0);
        forced.Should().Be(1);
        publisher.Events.OfType<OrderLineSaleCostRequestedEvent>().Should().ContainSingle();
    }

    [Fact]
    public async Task PublishAsync_IncompleteCost_IsRequestedAgain()
    {
        Guid orderLineId = Guid.NewGuid();
        InMemoryPnlLineStore lines = new InMemoryPnlLineStore();
        InMemoryOrderLineRefStore refs = new InMemoryOrderLineRefStore();
        InMemoryOrderLineCostStore costs = new InMemoryOrderLineCostStore();
        RecordingFinanceEventPublisher publisher = new RecordingFinanceEventPublisher();

        lines.Lines[orderLineId] = new PnlLine { OrderLineId = orderLineId, SaleDate = SaleDate };
        refs.Refs[orderLineId] = new OrderLineRef { OrderLineId = orderLineId, Quantity = 1 };
        costs.Costs[orderLineId] = new OrderLineCost
        {
            OrderLineId = orderLineId,
            AsOfDate = SaleDate,
            Status = OrderLineCostStatus.Resolved,
            IsComplete = false,
        };

        SaleCostRequestPublisher sut = new SaleCostRequestPublisher(lines, refs, costs, publisher);

        int published = await sut.PublishAsync(new[] { orderLineId }, force: false, CancellationToken.None);

        published.Should().Be(1);
        publisher.Events.OfType<OrderLineSaleCostRequestedEvent>().Should().ContainSingle();
    }
}

public class BackfillSaleCostsCommandTests
{
    [Fact]
    public async Task Handle_InvalidRange_ThrowsValidationException()
    {
        InMemoryPnlLineStore lines = new InMemoryPnlLineStore();
        InMemoryOrderLineRefStore refs = new InMemoryOrderLineRefStore();
        InMemoryOrderLineCostStore costs = new InMemoryOrderLineCostStore();
        RecordingFinanceEventPublisher publisher = new RecordingFinanceEventPublisher();
        BackfillSaleCostsCommandHandler handler = new BackfillSaleCostsCommandHandler(
            lines,
            new SaleCostRequestPublisher(lines, refs, costs, publisher));

        Func<Task> act = () => handler.Handle(
            new BackfillSaleCostsCommand
            {
                From = new DateOnly(2026, 8, 6),
                To = new DateOnly(2026, 8, 5),
            },
            CancellationToken.None);

        await act.Should().ThrowAsync<ValidationException>();
    }

    [Fact]
    public async Task Handle_RequestsSoldLinesInRangeForced()
    {
        Guid soldInRangeId = Guid.NewGuid();
        Guid soldOutOfRangeId = Guid.NewGuid();
        Guid noSaleId = Guid.NewGuid();
        InMemoryPnlLineStore lines = new InMemoryPnlLineStore();
        InMemoryOrderLineRefStore refs = new InMemoryOrderLineRefStore();
        InMemoryOrderLineCostStore costs = new InMemoryOrderLineCostStore();
        RecordingFinanceEventPublisher publisher = new RecordingFinanceEventPublisher();

        lines.Lines[soldInRangeId] = new PnlLine
        {
            OrderLineId = soldInRangeId,
            SaleDate = new DateOnly(2026, 8, 5),
        };
        lines.Lines[soldOutOfRangeId] = new PnlLine
        {
            OrderLineId = soldOutOfRangeId,
            SaleDate = new DateOnly(2026, 9, 5),
        };
        lines.Lines[noSaleId] = new PnlLine { OrderLineId = noSaleId, SaleDate = null };

        refs.Refs[soldInRangeId] = new OrderLineRef { OrderLineId = soldInRangeId, Quantity = 1 };
        refs.Refs[soldOutOfRangeId] = new OrderLineRef { OrderLineId = soldOutOfRangeId, Quantity = 1 };
        refs.Refs[noSaleId] = new OrderLineRef { OrderLineId = noSaleId, Quantity = 1 };

        BackfillSaleCostsCommandHandler handler = new BackfillSaleCostsCommandHandler(
            lines,
            new SaleCostRequestPublisher(lines, refs, costs, publisher));

        SaleCostBackfillResult result = await handler.Handle(
            new BackfillSaleCostsCommand
            {
                From = new DateOnly(2026, 8, 1),
                To = new DateOnly(2026, 8, 31),
            },
            CancellationToken.None);

        result.RequestedLines.Should().Be(1);
        OrderLineSaleCostRequestedEvent request = publisher.Events
            .OfType<OrderLineSaleCostRequestedEvent>()
            .Should().ContainSingle().Subject;
        request.Lines.Should().ContainSingle();
        request.Lines[0].OrderLineId.Should().Be(soldInRangeId);
    }
}
