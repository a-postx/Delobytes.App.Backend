using Delobytes.App.Backend.Finance.Application.Journal;
using Delobytes.App.Backend.Finance.Application.Models;
using Delobytes.App.Backend.Finance.Application.Projection;
using Delobytes.App.Backend.Finance.Domain.Entities;
using Delobytes.App.Backend.Finance.Domain.Enums;
using Delobytes.App.Backend.Finance.Infrastructure.Messaging.Consumers;
using Delobytes.App.Backend.Sales.Contracts.Events;
using Delobytes.App.Backend.Tests.Application.Finance.Fakes;
using Delobytes.Testing;
using FluentAssertions;
using MassTransit;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Delobytes.App.Backend.Tests.Application.Finance;

/// <summary>
/// Tests for <see cref="OrderLinesChangedConsumer"/>. The event is redelivered on any failure, so
/// the projection upsert and the recompute must both be idempotent.
/// </summary>
public class OrderLinesChangedConsumerTests
{
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 8, 3, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Consume_UpsertsRefsAndRecomputesTheLines()
    {
        // Arrange
        InMemoryPnlJournalStore journal = new InMemoryPnlJournalStore();
        InMemoryOrderLineRefStore refs = new InMemoryOrderLineRefStore();
        InMemoryPnlLineStore lines = new InMemoryPnlLineStore();
        InMemoryOrderLineCostStore costs = new InMemoryOrderLineCostStore();
        RecordingFinanceEventPublisher publisher = new RecordingFinanceEventPublisher();

        PnlLineProjector projector = new PnlLineProjector(
            journal,
            refs,
            costs,
            new InMemoryPnlExpectationStore(),
            lines,
            new FixedTimeProvider(Now),
            NullLogger<PnlLineProjector>.Instance);

        SaleCostRequestPublisher saleCostRequests = new SaleCostRequestPublisher(
            lines,
            refs,
            costs,
            publisher);

        OrderLinesChangedConsumer consumer = new OrderLinesChangedConsumer(
            refs,
            projector,
            saleCostRequests,
            new FixedTimeProvider(Now),
            NullLogger<OrderLinesChangedConsumer>.Instance);

        ChangedOrderLine line = new ChangedOrderLine
        {
            OrderLineId = Guid.NewGuid(),
            OrderId = Guid.NewGuid(),
            ChannelId = Guid.NewGuid(),
            ExternalOrderId = "order-1",
            ExternalLineId = "srid-1",
            ExternalProductId = "sku-1",
            ProductId = Guid.NewGuid(),
            Quantity = 1,
            OrderDate = Now,
            Currency = "RUB",
            IsNew = true,
            CostRelevantChange = true,
        };

        Mock<ConsumeContext<OrderLinesChangedEvent>> context = new Mock<ConsumeContext<OrderLinesChangedEvent>>();
        context.SetupGet(c => c.Message).Returns(new OrderLinesChangedEvent { Lines = new List<ChangedOrderLine> { line } });
        context.SetupGet(c => c.CancellationToken).Returns(CancellationToken.None);

        // Act
        await consumer.Consume(context.Object);
        await consumer.Consume(context.Object);

        // Assert
        refs.Refs.Should().ContainKey(line.OrderLineId);
        refs.Refs[line.OrderLineId].ExternalLineId.Should().Be("srid-1");
        refs.Refs[line.OrderLineId].ProductId.Should().Be(line.ProductId);
        refs.Refs.Should().HaveCount(1);

        lines.Lines.Should().ContainKey(line.OrderLineId);
    }

    [Fact]
    public async Task Consume_NewOrderLine_ReattributesPenaltyImportedBeforeTheLine()
    {
        // Arrange: an Ozon fine names the posting only, and the posting line has not arrived yet.
        InMemoryPnlJournalStore journal = new InMemoryPnlJournalStore();
        InMemoryOrderLineRefStore refs = new InMemoryOrderLineRefStore();
        InMemoryPnlLineStore lines = new InMemoryPnlLineStore();
        InMemoryOrderLineCostStore costs = new InMemoryOrderLineCostStore();
        RecordingFinanceEventPublisher publisher = new RecordingFinanceEventPublisher();

        JournalAppender appender = new JournalAppender(
            journal,
            refs,
            new FixedTimeProvider(Now),
            NullLogger<JournalAppender>.Instance);

        PnlEntry penalty = new PnlEntry
        {
            Id = Guid.NewGuid(),
            Source = PnlSource.OzonAccrual,
            ReportInstanceKey = string.Empty,
            ExternalEntryId = "70577072531",
            ChannelId = ChannelId,
            ExternalLineId = "posting-1",
            ExternalOrderId = null,
            ExternalProductId = string.Empty,
            Kind = PnlEntryKind.Component,
            Type = PnlEntryType.Penalty,
            Amount = 72m,
            Direction = PnlEntryDirection.Expense,
            Currency = "RUB",
            DocumentDate = new DateOnly(2026, 8, 1),
            PeriodFrom = new DateOnly(2026, 8, 1),
            PeriodTo = new DateOnly(2026, 8, 1),
            ImportedAt = Now,
            CreatedAt = Now,
        };

        JournalAppendResult appendResult = await appender.AppendAsync(new[] { penalty }, CancellationToken.None);
        appendResult.Appended.Should().Be(1);
        appendResult.Unattributed.Should().Be(1);
        appendResult.AffectedOrderLineIds.Should().BeEmpty();

        PnlLineProjector projector = new PnlLineProjector(
            journal,
            refs,
            costs,
            new InMemoryPnlExpectationStore(),
            lines,
            new FixedTimeProvider(Now),
            NullLogger<PnlLineProjector>.Instance);

        SaleCostRequestPublisher saleCostRequests = new SaleCostRequestPublisher(
            lines,
            refs,
            costs,
            publisher);

        OrderLinesChangedConsumer consumer = new OrderLinesChangedConsumer(
            refs,
            projector,
            saleCostRequests,
            new FixedTimeProvider(Now),
            NullLogger<OrderLinesChangedConsumer>.Instance);

        ChangedOrderLine line = new ChangedOrderLine
        {
            OrderLineId = Guid.NewGuid(),
            OrderId = Guid.NewGuid(),
            ChannelId = ChannelId,
            ExternalOrderId = "order-1",
            ExternalLineId = "posting-1",
            ExternalProductId = "sku-1",
            ProductId = Guid.NewGuid(),
            Quantity = 1,
            OrderDate = Now,
            Currency = "RUB",
            IsNew = true,
            CostRelevantChange = true,
        };

        Mock<ConsumeContext<OrderLinesChangedEvent>> context = new Mock<ConsumeContext<OrderLinesChangedEvent>>();
        context.SetupGet(c => c.Message).Returns(new OrderLinesChangedEvent { Lines = new List<ChangedOrderLine> { line } });
        context.SetupGet(c => c.CancellationToken).Returns(CancellationToken.None);

        // Act
        await consumer.Consume(context.Object);

        // Assert
        PnlLine stored = lines.Lines.Should().ContainKey(line.OrderLineId).WhoseValue;
        stored.PenaltyAmount.Should().Be(-72m);
        stored.NetRevenueAmount.Should().Be(-72m);
        stored.EntryCount.Should().Be(1);
    }

    private static readonly Guid ChannelId = Guid.Parse("11111111-1111-1111-1111-111111111111");
}
