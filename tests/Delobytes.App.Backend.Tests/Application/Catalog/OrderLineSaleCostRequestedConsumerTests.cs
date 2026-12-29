using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Application.Services.CostCalculation;
using Delobytes.App.Backend.Catalog.Contracts.Events;
using Delobytes.App.Backend.Catalog.Domain.Calculation;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Domain.Enums;
using Delobytes.App.Backend.Catalog.Infrastructure.Messaging.Consumers;
using Delobytes.App.Backend.Contracts.Accounting;
using Delobytes.App.Backend.Finance.Contracts.Events;
using Delobytes.Testing;
using FluentAssertions;
using MassTransit;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Delobytes.App.Backend.Tests.Application.Catalog;

/// <summary>
/// Tests for the Catalog consumer that resolves production costs for sold order lines. Finance sends
/// the tenant-local sale date, and the channel product may be resolved by identifier or by the
/// natural key.
/// </summary>
public class OrderLineSaleCostRequestedConsumerTests
{
    private static readonly Guid ChannelId = Guid.NewGuid();
    private static readonly Guid ProductId = Guid.NewGuid();
    private static readonly DateOnly SaleDate = new DateOnly(2026, 8, 5);

    [Fact]
    public async Task Consume_LineWithChannelProductId_CalculatesForTheLinkedProduct()
    {
        RecordingCostCalculator calculator = new RecordingCostCalculator(unitTotal: 10m);
        Guid channelProductId = Guid.NewGuid();
        Guid productId = Guid.NewGuid();

        OrderLineCostsResolvedEvent? published = await ConsumeAsync(
            calculator,
            Links(channelLinks: new[] { (channelProductId, productId) }),
            BuildLine(channelProductId: channelProductId, quantity: 1));

        published!.Results.Should().ContainSingle();
        published.Results[0].Status.Should().Be(OrderLineCostStatus.Resolved);
        published.Results[0].ProductId.Should().Be(productId);
        published.Results[0].AsOfDate.Should().Be(SaleDate);
        calculator.LastProductId.Should().Be(productId);
        calculator.LastAsOf.Should().Be(SaleDate);
        calculator.Calls.Should().Be(1);
    }

    [Fact]
    public async Task Consume_LineWithChannelProductId_ResolvesTheProductInOneLookup()
    {
        RecordingCostCalculator calculator = new RecordingCostCalculator(unitTotal: 10m);
        Guid channelProductId = Guid.NewGuid();
        Guid productId = Guid.NewGuid();
        FakeChannelProductRepository repository = Links(channelLinks: new[] { (channelProductId, productId) });

        await ConsumeAsync(
            calculator,
            repository,
            BuildLine(channelProductId: channelProductId, quantity: 1),
            BuildLine(channelProductId: channelProductId, quantity: 1));

        repository.BatchLookups.Should().Be(1);
        repository.NaturalKeyLookups.Should().Be(0);
    }

    [Fact]
    public async Task Consume_ChannelProductUnknownToTheCatalogue_FallsBackToTheNaturalKey()
    {
        RecordingCostCalculator calculator = new RecordingCostCalculator(unitTotal: 10m);
        FakeChannelProductRepository repository = Links(
            naturalKeyLinks: new[] { (ChannelId, "sku-1", ProductId) });

        OrderLineCostsResolvedEvent? published = await ConsumeAsync(
            calculator,
            repository,
            BuildLine(channelProductId: Guid.NewGuid(), quantity: 1));

        published!.Results[0].Status.Should().Be(OrderLineCostStatus.Resolved);
        published.Results[0].ProductId.Should().Be(ProductId);
        repository.NaturalKeyLookups.Should().Be(1);
    }

    [Fact]
    public async Task Consume_LineWithoutChannelProductId_FallsBackToTheNaturalKey()
    {
        RecordingCostCalculator calculator = new RecordingCostCalculator(unitTotal: 10m);
        FakeChannelProductRepository repository = Links(
            naturalKeyLinks: new[] { (ChannelId, "sku-1", ProductId) });

        OrderLineCostsResolvedEvent? published = await ConsumeAsync(
            calculator,
            repository,
            BuildLine(channelProductId: null, quantity: 1));

        published!.Results[0].Status.Should().Be(OrderLineCostStatus.Resolved);
        published.Results[0].ProductId.Should().Be(ProductId);
    }

    [Fact]
    public async Task Consume_UnknownProduct_ReportsNotLinkedWithoutCalculating()
    {
        RecordingCostCalculator calculator = new RecordingCostCalculator(unitTotal: 10m);

        OrderLineCostsResolvedEvent? published = await ConsumeAsync(
            calculator,
            Links(),
            BuildLine(channelProductId: null, quantity: 1));

        published!.Results[0].Status.Should().Be(OrderLineCostStatus.ProductNotLinked);
        published.Results[0].ProductId.Should().BeNull();
        published.Results[0].AsOfDate.Should().Be(SaleDate);
        published.Results[0].IsComplete.Should().BeFalse();
        calculator.Calls.Should().Be(0);
    }

    [Fact]
    public async Task Consume_ArchivedLink_StillResolves()
    {
        RecordingCostCalculator calculator = new RecordingCostCalculator(unitTotal: 10m);
        FakeChannelProductRepository repository = Links(
            naturalKeyLinks: new[] { (ChannelId, "sku-1", ProductId) });

        OrderLineCostsResolvedEvent? published = await ConsumeAsync(
            calculator,
            repository,
            BuildLine(channelProductId: null, quantity: 1));

        published!.Results[0].Status.Should().Be(OrderLineCostStatus.Resolved);
    }

    [Fact]
    public async Task Consume_TwoLinesOfTheSameProductAndSaleDate_CalculatesOnceAndMultipliesQuantity()
    {
        RecordingCostCalculator calculator = new RecordingCostCalculator(unitTotal: 10m);
        Guid channelProductId = Guid.NewGuid();
        Guid productId = Guid.NewGuid();

        OrderLineCostsResolvedEvent? published = await ConsumeAsync(
            calculator,
            Links(channelLinks: new[] { (channelProductId, productId) }),
            BuildLine(channelProductId: channelProductId, quantity: 1),
            BuildLine(channelProductId: channelProductId, quantity: 3));

        calculator.Calls.Should().Be(1);
        published!.Results.Should().HaveCount(2);
        published.Results[1].TotalCost.Should().Be(30m);
        published.Results.Should().OnlyContain(result => result.ProductId == productId);
    }

    [Fact]
    public async Task Consume_IncompleteBreakdown_IsPassedThrough()
    {
        RecordingCostCalculator calculator = new RecordingCostCalculator(
            unitTotal: 10m,
            warnings: new[] { new CostWarning(CostWarningReason.BomMissing) });

        Guid channelProductId = Guid.NewGuid();

        OrderLineCostsResolvedEvent? published = await ConsumeAsync(
            calculator,
            Links(channelLinks: new[] { (channelProductId, ProductId) }),
            BuildLine(channelProductId: channelProductId, quantity: 1));

        published!.Results[0].IsComplete.Should().BeFalse();
        published.Results[0].WarningTypes.Should().Contain(nameof(CostWarningType.MissingBom));
    }

    private static async Task<OrderLineCostsResolvedEvent?> ConsumeAsync(
        RecordingCostCalculator calculator,
        FakeChannelProductRepository links,
        params SaleCostRequestLine[] lines)
    {
        RecordingCatalogEventPublisher publisher = new RecordingCatalogEventPublisher();

        OrderLineSaleCostRequestedConsumer consumer = new OrderLineSaleCostRequestedConsumer(
            links,
            calculator,
            publisher,
            TimeProvider.System,
            NullLogger<OrderLineSaleCostRequestedConsumer>.Instance);

        Mock<ConsumeContext<OrderLineSaleCostRequestedEvent>> context =
            new Mock<ConsumeContext<OrderLineSaleCostRequestedEvent>>();
        context.SetupGet(c => c.Message).Returns(new OrderLineSaleCostRequestedEvent { Lines = lines.ToList() });
        context.SetupGet(c => c.CancellationToken).Returns(CancellationToken.None);

        await consumer.Consume(context.Object);

        return publisher.Events.OfType<OrderLineCostsResolvedEvent>().SingleOrDefault();
    }

    private static SaleCostRequestLine BuildLine(Guid? channelProductId, int quantity, DateOnly? saleDate = null)
    {
        return new SaleCostRequestLine
        {
            OrderLineId = Guid.NewGuid(),
            ChannelId = ChannelId,
            ExternalProductId = "sku-1",
            ChannelProductId = channelProductId,
            Quantity = quantity,
            SaleDate = saleDate ?? SaleDate,
        };
    }

    private sealed class RecordingCostCalculator : ICostCalculator
    {
        private readonly decimal _unitTotal;
        private readonly IReadOnlyList<CostWarning> _warnings;

        public RecordingCostCalculator(decimal unitTotal, IReadOnlyList<CostWarning>? warnings = null)
        {
            _unitTotal = unitTotal;
            _warnings = warnings ?? Array.Empty<CostWarning>();
        }

        public int Calls { get; private set; }

        public Guid LastProductId { get; private set; }

        public DateOnly LastAsOf { get; private set; }

        public Task<CostBreakdown> CalculateAsync(Guid productId, DateOnly asOf, CancellationToken ct)
        {
            Calls++;
            LastProductId = productId;
            LastAsOf = asOf;

            return Task.FromResult(new CostBreakdown(
                productId,
                asOf,
                1m,
                2m,
                3m,
                4m,
                _unitTotal,
                Array.Empty<CostLine>(),
                _warnings));
        }

        public Task<CostBreakdown> CalculateForLinesAsync(
            Guid productId,
            DateOnly asOf,
            IReadOnlyList<CostCalculationLine> lines,
            CancellationToken ct)
        {
            throw new NotSupportedException();
        }
    }

    private static FakeChannelProductRepository Links(
        (Guid ChannelProductId, Guid ProductId)[]? channelLinks = null,
        (Guid ChannelId, string ExternalProductId, Guid ProductId)[]? naturalKeyLinks = null)
    {
        return new FakeChannelProductRepository(channelLinks, naturalKeyLinks);
    }

    private sealed class FakeChannelProductRepository : IChannelProductRepository
    {
        private readonly Dictionary<Guid, Guid> _byChannelProductId;
        private readonly Dictionary<(Guid, string), Guid> _byNaturalKey;

        public FakeChannelProductRepository(
            (Guid ChannelProductId, Guid ProductId)[]? channelLinks,
            (Guid ChannelId, string ExternalProductId, Guid ProductId)[]? naturalKeyLinks)
        {
            _byChannelProductId = (channelLinks ?? Array.Empty<(Guid, Guid)>())
                .ToDictionary(link => link.ChannelProductId, link => link.ProductId);

            _byNaturalKey = (naturalKeyLinks ?? Array.Empty<(Guid, string, Guid)>())
                .ToDictionary(link => (link.ChannelId, link.ExternalProductId), link => link.ProductId);
        }

        public int BatchLookups { get; private set; }

        public int NaturalKeyLookups { get; private set; }

        public Task<IReadOnlyList<ChannelProduct>> GetAbandonedLinksAsync(
            Guid channelId,
            DateTimeOffset syncedBefore,
            CancellationToken cancellationToken)
        {
            return Task.FromResult<IReadOnlyList<ChannelProduct>>(Array.Empty<ChannelProduct>());
        }

        public Task SaveChangesAsync(CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

        public Task<IReadOnlyDictionary<string, ChannelProduct>> GetByExternalIdsAsync(
            Guid channelId,
            IReadOnlyCollection<string> externalProductIds,
            CancellationToken cancellationToken)
        {
            return Task.FromResult<IReadOnlyDictionary<string, ChannelProduct>>(
                new Dictionary<string, ChannelProduct>(StringComparer.Ordinal));
        }

        public Task<Guid?> FindProductIdAsync(
            Guid channelId,
            string externalProductId,
            CancellationToken cancellationToken)
        {
            NaturalKeyLookups++;

            return Task.FromResult(
                _byNaturalKey.TryGetValue((channelId, externalProductId), out Guid id) ? (Guid?)id : null);
        }

        public Task<IReadOnlyDictionary<Guid, Guid>> GetProductIdsByChannelProductIdsAsync(
            IReadOnlyCollection<Guid> channelProductIds,
            CancellationToken cancellationToken)
        {
            BatchLookups++;

            IReadOnlyDictionary<Guid, Guid> resolved = channelProductIds
                .Where(_byChannelProductId.ContainsKey)
                .Distinct()
                .ToDictionary(id => id, id => _byChannelProductId[id]);

            return Task.FromResult(resolved);
        }
    }
}
