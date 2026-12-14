using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Sales.Application.Models;
using Delobytes.App.Backend.Sales.Domain.Entities;
using Delobytes.App.Backend.Sales.Domain.Enums;
using Delobytes.App.Backend.Sales.Infrastructure.Persistence;
using Delobytes.App.Backend.Sales.Infrastructure.Persistence.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Tests.Infrastructure.Sales;

/// <summary>
/// OrderStatsRepository against a seeded SalesDbContext. The contract: only surviving lines of
/// the current tenant, in the tenant currency on both the order and the line, inside the
/// half-open UTC window, optionally narrowed by channel, aggregated into one row per
/// tenant-local day. Tenant isolation here must come from the context's global query filter, not
/// from a hand-written predicate.
/// </summary>
public class OrderStatsRepositoryTests
{
    private const string Currency = "RUB";

    // Moscow is UTC+3 with no DST in the tested period, so 21:00Z is already the next local day.
    private const string TimeZoneId = "Europe/Moscow";

    private static readonly DateTimeOffset WindowFromUtc = new(2026, 1, 4, 14, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset WindowToUtcExclusive = new(2026, 1, 11, 14, 0, 0, TimeSpan.Zero);

    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _channelId = Guid.NewGuid();
    private readonly Guid _otherChannelId = Guid.NewGuid();

    [Fact]
    public async Task GetDailyTotalsAsync_LineOfAnotherTenant_IsNeverReturned()
    {
        // Arrange
        string databaseName = Guid.NewGuid().ToString();
        Guid otherTenantId = Guid.NewGuid();

        SalesDbContext otherTenantContext = BuildContext(otherTenantId, databaseName);
        otherTenantContext.Orders.Add(BuildOrder(_channelId, new DateTimeOffset(2026, 1, 6, 12, 0, 0, TimeSpan.Zero)));
        await otherTenantContext.SaveChangesAsync();

        SalesDbContext currentTenantContext = BuildContext(_tenantId, databaseName);
        currentTenantContext.Orders.Add(BuildOrder(
            _channelId,
            new DateTimeOffset(2026, 1, 7, 12, 0, 0, TimeSpan.Zero),
            quantity: 2));
        await currentTenantContext.SaveChangesAsync();

        OrderStatsRepository repository = new(currentTenantContext);

        // Act
        IReadOnlyList<OrderDailyTotal> daily = await repository.GetDailyTotalsAsync(
            WindowFromUtc,
            WindowToUtcExclusive,
            Currency,
            null,
            TimeZoneId,
            CancellationToken.None);

        // Assert
        daily.Should().ContainSingle()
            .Which.Should().BeEquivalentTo(new { Day = new DateOnly(2026, 1, 7), Quantity = 2, OrderCount = 1 });

        // The other tenant's row still exists; it is only invisible through the query filter.
        List<Order> allOrders = await currentTenantContext.Orders.IgnoreQueryFilters().ToListAsync();
        allOrders.Should().HaveCount(2);
    }

    [Fact]
    public async Task GetDailyTotalsAsync_CancelledLine_IsExcluded()
    {
        // Arrange
        string databaseName = Guid.NewGuid().ToString();
        SalesDbContext setupContext = BuildContext(_tenantId, databaseName);

        setupContext.Orders.Add(BuildOrder(
            _channelId,
            new DateTimeOffset(2026, 1, 6, 12, 0, 0, TimeSpan.Zero),
            lineIsCancelled: true));
        await setupContext.SaveChangesAsync();

        OrderStatsRepository repository = new(BuildContext(_tenantId, databaseName));

        // Act
        IReadOnlyList<OrderDailyTotal> daily = await repository.GetDailyTotalsAsync(
            WindowFromUtc,
            WindowToUtcExclusive,
            Currency,
            null,
            TimeZoneId,
            CancellationToken.None);

        // Assert
        daily.Should().BeEmpty();
    }

    [Fact]
    public async Task GetDailyTotalsAsync_LineInDifferentCurrency_IsExcluded()
    {
        // Arrange: the order matches the tenant currency, only the line does not.
        string databaseName = Guid.NewGuid().ToString();
        SalesDbContext setupContext = BuildContext(_tenantId, databaseName);

        setupContext.Orders.Add(BuildOrder(
            _channelId,
            new DateTimeOffset(2026, 1, 6, 12, 0, 0, TimeSpan.Zero),
            lineCurrency: "USD"));
        await setupContext.SaveChangesAsync();

        OrderStatsRepository repository = new(BuildContext(_tenantId, databaseName));

        // Act
        IReadOnlyList<OrderDailyTotal> daily = await repository.GetDailyTotalsAsync(
            WindowFromUtc,
            WindowToUtcExclusive,
            Currency,
            null,
            TimeZoneId,
            CancellationToken.None);

        // Assert
        daily.Should().BeEmpty();
    }

    [Fact]
    public async Task GetDailyTotalsAsync_OrderInDifferentCurrency_IsExcluded()
    {
        // Arrange: the line matches the tenant currency, only the order does not.
        string databaseName = Guid.NewGuid().ToString();
        SalesDbContext setupContext = BuildContext(_tenantId, databaseName);

        setupContext.Orders.Add(BuildOrder(
            _channelId,
            new DateTimeOffset(2026, 1, 6, 12, 0, 0, TimeSpan.Zero),
            orderCurrency: "USD"));
        await setupContext.SaveChangesAsync();

        OrderStatsRepository repository = new(BuildContext(_tenantId, databaseName));

        // Act
        IReadOnlyList<OrderDailyTotal> daily = await repository.GetDailyTotalsAsync(
            WindowFromUtc,
            WindowToUtcExclusive,
            Currency,
            null,
            TimeZoneId,
            CancellationToken.None);

        // Assert
        daily.Should().BeEmpty();
    }

    [Fact]
    public async Task GetDailyTotalsAsync_ChannelSupplied_NarrowsToThatChannelOnly()
    {
        // Arrange
        string databaseName = Guid.NewGuid().ToString();
        SalesDbContext setupContext = BuildContext(_tenantId, databaseName);

        setupContext.Orders.Add(BuildOrder(
            _channelId,
            new DateTimeOffset(2026, 1, 6, 12, 0, 0, TimeSpan.Zero),
            unitPrice: 100m));
        setupContext.Orders.Add(BuildOrder(
            _otherChannelId,
            new DateTimeOffset(2026, 1, 7, 12, 0, 0, TimeSpan.Zero),
            unitPrice: 200m));
        await setupContext.SaveChangesAsync();

        OrderStatsRepository repository = new(BuildContext(_tenantId, databaseName));

        // Act
        IReadOnlyList<OrderDailyTotal> daily = await repository.GetDailyTotalsAsync(
            WindowFromUtc,
            WindowToUtcExclusive,
            Currency,
            _channelId,
            TimeZoneId,
            CancellationToken.None);

        // Assert
        daily.Should().ContainSingle().Which.Amount.Should().Be(100m);
    }

    [Fact]
    public async Task GetDailyTotalsAsync_ChannelOmitted_ReturnsAllChannels()
    {
        // Arrange
        string databaseName = Guid.NewGuid().ToString();
        SalesDbContext setupContext = BuildContext(_tenantId, databaseName);

        setupContext.Orders.Add(BuildOrder(
            _channelId,
            new DateTimeOffset(2026, 1, 6, 12, 0, 0, TimeSpan.Zero),
            unitPrice: 100m));
        setupContext.Orders.Add(BuildOrder(
            _otherChannelId,
            new DateTimeOffset(2026, 1, 7, 12, 0, 0, TimeSpan.Zero),
            unitPrice: 200m));
        await setupContext.SaveChangesAsync();

        OrderStatsRepository repository = new(BuildContext(_tenantId, databaseName));

        // Act
        IReadOnlyList<OrderDailyTotal> daily = await repository.GetDailyTotalsAsync(
            WindowFromUtc,
            WindowToUtcExclusive,
            Currency,
            null,
            TimeZoneId,
            CancellationToken.None);

        // Assert
        daily.Select(total => total.Amount).Should().BeEquivalentTo(new[] { 100m, 200m });
    }

    [Fact]
    public async Task GetDailyTotalsAsync_OrderDateExactlyAtFromUtc_IsIncluded()
    {
        // Arrange: the lower bound is inclusive.
        string databaseName = Guid.NewGuid().ToString();
        SalesDbContext setupContext = BuildContext(_tenantId, databaseName);

        setupContext.Orders.Add(BuildOrder(_channelId, WindowFromUtc));
        await setupContext.SaveChangesAsync();

        OrderStatsRepository repository = new(BuildContext(_tenantId, databaseName));

        // Act
        IReadOnlyList<OrderDailyTotal> daily = await repository.GetDailyTotalsAsync(
            WindowFromUtc,
            WindowToUtcExclusive,
            Currency,
            null,
            TimeZoneId,
            CancellationToken.None);

        // Assert: 2026-01-04T14:00Z is 17:00 local, still 2026-01-04.
        daily.Should().ContainSingle().Which.Day.Should().Be(new DateOnly(2026, 1, 4));
    }

    [Fact]
    public async Task GetDailyTotalsAsync_OrderDateExactlyAtToUtcExclusive_IsExcluded()
    {
        // Arrange: the upper bound is exclusive, so the first instant outside the window drops out.
        string databaseName = Guid.NewGuid().ToString();
        SalesDbContext setupContext = BuildContext(_tenantId, databaseName);

        setupContext.Orders.Add(BuildOrder(_channelId, WindowToUtcExclusive));
        await setupContext.SaveChangesAsync();

        OrderStatsRepository repository = new(BuildContext(_tenantId, databaseName));

        // Act
        IReadOnlyList<OrderDailyTotal> daily = await repository.GetDailyTotalsAsync(
            WindowFromUtc,
            WindowToUtcExclusive,
            Currency,
            null,
            TimeZoneId,
            CancellationToken.None);

        // Assert
        daily.Should().BeEmpty();
    }

    [Fact]
    public async Task GetDailyTotalsAsync_OrderBeforeWindow_IsExcluded()
    {
        // Arrange
        string databaseName = Guid.NewGuid().ToString();
        SalesDbContext setupContext = BuildContext(_tenantId, databaseName);

        setupContext.Orders.Add(BuildOrder(_channelId, WindowFromUtc.AddTicks(-1)));
        await setupContext.SaveChangesAsync();

        OrderStatsRepository repository = new(BuildContext(_tenantId, databaseName));

        // Act
        IReadOnlyList<OrderDailyTotal> daily = await repository.GetDailyTotalsAsync(
            WindowFromUtc,
            WindowToUtcExclusive,
            Currency,
            null,
            TimeZoneId,
            CancellationToken.None);

        // Assert
        daily.Should().BeEmpty();
    }

    [Fact]
    public async Task GetDailyTotalsAsync_LateUtcEvening_FallsOnTheNextTenantLocalDay()
    {
        // Arrange: 2026-01-05T21:30Z is still 2026-01-05 in UTC but already 2026-01-06 in Moscow.
        string databaseName = Guid.NewGuid().ToString();
        SalesDbContext setupContext = BuildContext(_tenantId, databaseName);

        setupContext.Orders.Add(BuildOrder(
            _channelId,
            new DateTimeOffset(2026, 1, 5, 21, 30, 0, TimeSpan.Zero),
            quantity: 2,
            unitPrice: 100m));
        await setupContext.SaveChangesAsync();

        OrderStatsRepository repository = new(BuildContext(_tenantId, databaseName));

        // Act
        IReadOnlyList<OrderDailyTotal> daily = await repository.GetDailyTotalsAsync(
            WindowFromUtc,
            WindowToUtcExclusive,
            Currency,
            null,
            TimeZoneId,
            CancellationToken.None);

        // Assert
        daily.Should().ContainSingle();
        daily[0].Day.Should().Be(new DateOnly(2026, 1, 6));
        daily[0].Quantity.Should().Be(2);
        daily[0].Amount.Should().Be(200m);
    }

    [Fact]
    public async Task GetDailyTotalsAsync_MultipleDays_ProducesOneRowPerLocalDay()
    {
        // Arrange: two orders on the same local day and one on the next.
        string databaseName = Guid.NewGuid().ToString();
        SalesDbContext setupContext = BuildContext(_tenantId, databaseName);

        setupContext.Orders.Add(BuildOrder(_channelId, new DateTimeOffset(2026, 1, 6, 8, 0, 0, TimeSpan.Zero), quantity: 1, unitPrice: 100m));
        setupContext.Orders.Add(BuildOrder(_channelId, new DateTimeOffset(2026, 1, 6, 9, 0, 0, TimeSpan.Zero), quantity: 2, unitPrice: 50m));
        setupContext.Orders.Add(BuildOrder(_channelId, new DateTimeOffset(2026, 1, 7, 8, 0, 0, TimeSpan.Zero), quantity: 3, unitPrice: 10m));
        await setupContext.SaveChangesAsync();

        OrderStatsRepository repository = new(BuildContext(_tenantId, databaseName));

        // Act
        IReadOnlyList<OrderDailyTotal> daily = await repository.GetDailyTotalsAsync(
            WindowFromUtc,
            WindowToUtcExclusive,
            Currency,
            null,
            TimeZoneId,
            CancellationToken.None);

        // Assert
        daily.Should().HaveCount(2);
        daily.Should().BeEquivalentTo(new[]
        {
            new { Day = new DateOnly(2026, 1, 6), Quantity = 3, Amount = 200m, OrderCount = 2 },
            new { Day = new DateOnly(2026, 1, 7), Quantity = 3, Amount = 30m, OrderCount = 1 },
        });
    }

    [Fact]
    public async Task GetDailyTotalsAsync_NullUnitPrice_ContributesZeroAmountButStillCountsQuantity()
    {
        // Arrange
        string databaseName = Guid.NewGuid().ToString();
        SalesDbContext setupContext = BuildContext(_tenantId, databaseName);

        setupContext.Orders.Add(BuildOrder(
            _channelId,
            new DateTimeOffset(2026, 1, 6, 12, 0, 0, TimeSpan.Zero),
            quantity: 1,
            unitPrice: null));
        await setupContext.SaveChangesAsync();

        OrderStatsRepository repository = new(BuildContext(_tenantId, databaseName));

        // Act
        IReadOnlyList<OrderDailyTotal> daily = await repository.GetDailyTotalsAsync(
            WindowFromUtc,
            WindowToUtcExclusive,
            Currency,
            null,
            TimeZoneId,
            CancellationToken.None);

        // Assert
        daily.Should().ContainSingle();
        daily[0].Quantity.Should().Be(1);
        daily[0].Amount.Should().Be(0m);
        daily[0].OrderCount.Should().Be(1);
    }

    [Fact]
    public async Task GetDailyTotalsAsync_MultipleLinesSameOrder_CountsOrderOncePerDay()
    {
        // Arrange
        string databaseName = Guid.NewGuid().ToString();
        SalesDbContext setupContext = BuildContext(_tenantId, databaseName);

        DateTimeOffset orderDate = new(2026, 1, 6, 12, 0, 0, TimeSpan.Zero);
        Order order = BuildOrder(_channelId, orderDate, quantity: 1, unitPrice: 100m);
        order.Lines.Add(new OrderLine
        {
            Id = Guid.NewGuid(),
            LineKey = Guid.NewGuid().ToString(),
            ExternalProductId = "nm-101",
            Quantity = 1,
            UnitPrice = 50m,
            Currency = Currency,
            CreatedAt = orderDate,
        });
        setupContext.Orders.Add(order);
        await setupContext.SaveChangesAsync();

        OrderStatsRepository repository = new(BuildContext(_tenantId, databaseName));

        // Act
        IReadOnlyList<OrderDailyTotal> daily = await repository.GetDailyTotalsAsync(
            WindowFromUtc,
            WindowToUtcExclusive,
            Currency,
            null,
            TimeZoneId,
            CancellationToken.None);

        // Assert
        daily.Should().ContainSingle();
        daily[0].Quantity.Should().Be(2);
        daily[0].Amount.Should().Be(150m);
        daily[0].OrderCount.Should().Be(1);
    }

    [Fact]
    public async Task GetDailyTotalsAsync_MatchingLine_ReturnsAggregatesWithoutTracking()
    {
        // Arrange
        string databaseName = Guid.NewGuid().ToString();
        SalesDbContext setupContext = BuildContext(_tenantId, databaseName);

        DateTimeOffset orderDate = new(2026, 1, 6, 12, 0, 0, TimeSpan.Zero);
        Order order = BuildOrder(_channelId, orderDate, quantity: 3, unitPrice: 149.99m);
        setupContext.Orders.Add(order);
        await setupContext.SaveChangesAsync();

        SalesDbContext readContext = BuildContext(_tenantId, databaseName);
        OrderStatsRepository repository = new(readContext);

        // Act
        IReadOnlyList<OrderDailyTotal> daily = await repository.GetDailyTotalsAsync(
            WindowFromUtc,
            WindowToUtcExclusive,
            Currency,
            null,
            TimeZoneId,
            CancellationToken.None);

        // Assert
        daily.Should().ContainSingle();
        daily[0].Day.Should().Be(new DateOnly(2026, 1, 6));
        daily[0].Quantity.Should().Be(3);
        daily[0].Amount.Should().Be(449.97m);

        readContext.ChangeTracker.Entries().Should().BeEmpty();
    }

    private SalesDbContext BuildContext(Guid tenantId, string databaseName)
    {
        DbContextOptions<SalesDbContext> options = new DbContextOptionsBuilder<SalesDbContext>()
            .UseInMemoryDatabase(databaseName)
            .Options;

        Mock<ITenantContext> tenantContextMock = new();
        tenantContextMock.Setup(t => t.TenantId).Returns(tenantId);

        return new SalesDbContext(options, tenantContextMock.Object);
    }

    private Order BuildOrder(
        Guid channelId,
        DateTimeOffset orderDate,
        bool lineIsCancelled = false,
        string lineCurrency = Currency,
        string orderCurrency = Currency,
        int quantity = 1,
        decimal? unitPrice = 1500m)
    {
        OrderLine line = new()
        {
            Id = Guid.NewGuid(),
            LineKey = Guid.NewGuid().ToString(),
            ExternalProductId = "nm-100",
            Quantity = quantity,
            UnitPrice = unitPrice,
            Currency = lineCurrency,
            IsCancelled = lineIsCancelled,
            CreatedAt = orderDate,
        };

        Order order = new()
        {
            Id = Guid.NewGuid(),
            ChannelId = channelId,
            ExternalOrderId = Guid.NewGuid().ToString(),
            OrderDate = orderDate,
            Status = OrderStatus.Processing,
            ExternalStatus = "active",
            Currency = orderCurrency,
            FirstImportedAt = orderDate,
            LastImportedAt = orderDate,
            CreatedAt = orderDate,
        };

        order.Lines.Add(line);

        return order;
    }
}
