using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Contracts.Accounting;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Sales.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Sales.Application.Models;
using Delobytes.App.Backend.Sales.Application.Queries.Orders;
using Delobytes.Testing;
using FluentAssertions;
using FluentValidation;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Tests.Application.Sales;

/// <summary>
/// Tests for GetOrdersChartQueryHandler. Covers default resolution against the tenant's time
/// zone (not UTC), explicit versus adaptive granularity, forwarding of the channel filter and
/// the tenant currency to the repository, the UTC window handed to the repository, and the
/// validation and authorization failures required by the API contract.
/// </summary>
public class GetOrdersChartQueryHandlerTests
{
    private const string Currency = "RUB";

    // Vladivostok is UTC+10 with no DST: a UTC instant of 20:00 on 2026-01-10 is already
    // 2026-01-11 in the tenant's calendar, so a UTC-based default is caught by these tests.
    private const string TenantTimeZoneId = "Asia/Vladivostok";

    private static readonly DateTimeOffset PinnedUtcNow = new(2026, 1, 10, 20, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly TenantToday = new(2026, 1, 11);

    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Mock<IOrderStatsRepository> _repositoryMock = new();
    private readonly Mock<ITenantSettingsProvider> _settingsProviderMock = new();

    public GetOrdersChartQueryHandlerTests()
    {
        _settingsProviderMock
            .Setup(p => p.GetAccountingSettingsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TenantAccountingSettings { Currency = Currency, TimeZoneId = TenantTimeZoneId });

        _repositoryMock
            .Setup(r => r.GetDailyTotalsAsync(
                It.IsAny<DateTimeOffset>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<string>(),
                It.IsAny<Guid?>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyList<OrderDailyTotal>)new List<OrderDailyTotal>());
    }

    [Fact]
    public async Task Handle_NoDates_DefaultsToSevenTenantLocalDaysEndingToday()
    {
        // Arrange
        GetOrdersChartQueryHandler handler = BuildHandler();

        // Act
        GetOrdersChartResponse response = await handler.Handle(new GetOrdersChartQuery(), CancellationToken.None);

        // Assert: 2026-01-11 is "today" only in the tenant zone; in UTC it is still 2026-01-10.
        response.To.Should().Be(TenantToday);
        response.From.Should().Be(new DateOnly(2026, 1, 5));
        response.Points.Should().HaveCount(7);
        response.Points[0].PeriodStart.Should().Be(new DateOnly(2026, 1, 5));
        response.Points[^1].PeriodStart.Should().Be(TenantToday);
    }

    [Fact]
    public async Task Handle_OnlyToGiven_ResolvesFromAsSixDaysBeforeTo()
    {
        // Arrange: a partial request must still produce the 7-day default window.
        GetOrdersChartQueryHandler handler = BuildHandler();
        GetOrdersChartQuery query = new() { To = new DateOnly(2026, 1, 20) };

        // Act
        GetOrdersChartResponse response = await handler.Handle(query, CancellationToken.None);

        // Assert
        response.To.Should().Be(new DateOnly(2026, 1, 20));
        response.From.Should().Be(new DateOnly(2026, 1, 14));
        response.Points.Should().HaveCount(7);
    }

    [Fact]
    public async Task Handle_OnlyFromGiven_ResolvesToAsTenantToday()
    {
        // Arrange
        GetOrdersChartQueryHandler handler = BuildHandler();
        GetOrdersChartQuery query = new() { From = new DateOnly(2026, 1, 9) };

        // Act
        GetOrdersChartResponse response = await handler.Handle(query, CancellationToken.None);

        // Assert
        response.From.Should().Be(new DateOnly(2026, 1, 9));
        response.To.Should().Be(TenantToday);
    }

    [Fact]
    public async Task Handle_ExplicitGranularity_EchoesClientChoiceInsteadOfAdaptiveDefault()
    {
        // Arrange: a three-day range would adaptively resolve to Day; the client asked for Month.
        GetOrdersChartQueryHandler handler = BuildHandler();
        GetOrdersChartQuery query = new()
        {
            From = new DateOnly(2026, 1, 9),
            To = TenantToday,
            Granularity = ChartGranularity.Month,
        };

        // Act
        GetOrdersChartResponse response = await handler.Handle(query, CancellationToken.None);

        // Assert
        response.Granularity.Should().Be(ChartGranularity.Month);
        response.Points.Should().ContainSingle()
            .Which.PeriodStart.Should().Be(new DateOnly(2026, 1, 1));
    }

    [Theory]
    [InlineData(31, ChartGranularity.Day)]
    [InlineData(32, ChartGranularity.Week)]
    [InlineData(120, ChartGranularity.Week)]
    [InlineData(121, ChartGranularity.Month)]
    public async Task Handle_OmittedGranularity_FollowsAdaptiveThresholds(int rangeDays, ChartGranularity expected)
    {
        // Arrange
        GetOrdersChartQueryHandler handler = BuildHandler();
        DateOnly from = new(2026, 1, 1);
        GetOrdersChartQuery query = new() { From = from, To = from.AddDays(rangeDays - 1) };

        // Act
        GetOrdersChartResponse response = await handler.Handle(query, CancellationToken.None);

        // Assert
        response.Granularity.Should().Be(expected);
    }

    [Fact]
    public async Task Handle_ChannelIdGiven_ForwardsItToRepositoryUnchanged()
    {
        // Arrange
        Guid channelId = Guid.NewGuid();
        GetOrdersChartQueryHandler handler = BuildHandler();
        GetOrdersChartQuery query = new() { ChannelId = channelId };

        // Act
        GetOrdersChartResponse response = await handler.Handle(query, CancellationToken.None);

        // Assert
        response.ChannelId.Should().Be(channelId);

        _repositoryMock.Verify(
            r => r.GetDailyTotalsAsync(
                It.IsAny<DateTimeOffset>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<string>(),
                channelId,
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_ChannelIdOmitted_ForwardsNullAndEchoesNull()
    {
        // Arrange
        GetOrdersChartQueryHandler handler = BuildHandler();

        // Act
        GetOrdersChartResponse response = await handler.Handle(new GetOrdersChartQuery(), CancellationToken.None);

        // Assert
        response.ChannelId.Should().BeNull();

        _repositoryMock.Verify(
            r => r.GetDailyTotalsAsync(
                It.IsAny<DateTimeOffset>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<string>(),
                (Guid?)null,
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_TenantTimeZoneIsNotUtc_ConvertsWindowBoundariesThroughThatZone()
    {
        // Arrange: 2026-01-05..2026-01-11 local in UTC+10 is 2026-01-04T14:00Z through
        // 2026-01-11T14:00Z. A naive "UTC midnight + 1 day" exclusive bound would be 2026-01-12T00:00Z.
        GetOrdersChartQueryHandler handler = BuildHandler();

        // Act
        await handler.Handle(new GetOrdersChartQuery(), CancellationToken.None);

        // Assert
        DateTimeOffset expectedFromUtc = new(2026, 1, 4, 14, 0, 0, TimeSpan.Zero);
        DateTimeOffset expectedToUtcExclusive = new(2026, 1, 11, 14, 0, 0, TimeSpan.Zero);

        _repositoryMock.Verify(
            r => r.GetDailyTotalsAsync(
                expectedFromUtc,
                expectedToUtcExclusive,
                It.IsAny<string>(),
                It.IsAny<Guid?>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_ExplicitDatesGiven_UsesThemWithoutShiftingToTenantToday()
    {
        // Arrange
        GetOrdersChartQueryHandler handler = BuildHandler();
        GetOrdersChartQuery query = new()
        {
            From = new DateOnly(2025, 3, 1),
            To = new DateOnly(2025, 3, 31),
        };

        // Act
        GetOrdersChartResponse response = await handler.Handle(query, CancellationToken.None);

        // Assert
        response.From.Should().Be(new DateOnly(2025, 3, 1));
        response.To.Should().Be(new DateOnly(2025, 3, 31));
        response.Points.Should().HaveCount(31);
    }

    [Fact]
    public async Task Handle_RangeOfExactly366Days_IsAccepted()
    {
        // Arrange: the upper bound of the allowed range must not be rejected.
        GetOrdersChartQueryHandler handler = BuildHandler();
        DateOnly from = new(2026, 1, 1);
        GetOrdersChartQuery query = new() { From = from, To = from.AddDays(365) };

        // Act
        GetOrdersChartResponse response = await handler.Handle(query, CancellationToken.None);

        // Assert
        response.To.Should().Be(from.AddDays(365));
    }

    [Fact]
    public async Task Handle_ToEarlierThanFrom_ThrowsValidationExceptionOnToField()
    {
        // Arrange
        GetOrdersChartQueryHandler handler = BuildHandler();
        GetOrdersChartQuery query = new()
        {
            From = new DateOnly(2026, 1, 10),
            To = new DateOnly(2026, 1, 5),
        };

        // Act
        ValidationException exception = await Assert.ThrowsAsync<ValidationException>(
            () => handler.Handle(query, CancellationToken.None));

        // Assert
        exception.Errors.Should().ContainSingle()
            .Which.PropertyName.Should().Be(nameof(GetOrdersChartQuery.To));
    }

    [Fact]
    public async Task Handle_RangeOf367Days_ThrowsValidationExceptionOnToField()
    {
        // Arrange
        GetOrdersChartQueryHandler handler = BuildHandler();
        DateOnly from = new(2026, 1, 1);
        GetOrdersChartQuery query = new() { From = from, To = from.AddDays(366) };

        // Act
        ValidationException exception = await Assert.ThrowsAsync<ValidationException>(
            () => handler.Handle(query, CancellationToken.None));

        // Assert
        exception.Errors.Should().ContainSingle()
            .Which.PropertyName.Should().Be(nameof(GetOrdersChartQuery.To));
    }

    [Fact]
    public async Task Handle_InvalidRange_DoesNotQueryTheRepository()
    {
        // Arrange: validation must fail closed, before any money-bearing read.
        GetOrdersChartQueryHandler handler = BuildHandler();
        GetOrdersChartQuery query = new()
        {
            From = new DateOnly(2026, 1, 10),
            To = new DateOnly(2026, 1, 5),
        };

        // Act
        Func<Task> act = () => handler.Handle(query, CancellationToken.None);
        await act.Should().ThrowAsync<ValidationException>();

        // Assert
        _repositoryMock.Verify(
            r => r.GetDailyTotalsAsync(
                It.IsAny<DateTimeOffset>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<string>(),
                It.IsAny<Guid?>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_MissingTenant_PropagatesTheSettingsProviderFailure()
    {
        // Arrange: the handler takes its settings from the provider instead of reading the tenant
        // itself, so a missing tenant must fail there and must not be swallowed here.
        _settingsProviderMock
            .Setup(p => p.GetAccountingSettingsAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new UnauthorizedAccessException("Пользователь не аутентифицирован."));

        GetOrdersChartQueryHandler handler = BuildHandler();

        // Act
        Func<Task> act = () => handler.Handle(new GetOrdersChartQuery(), CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<UnauthorizedAccessException>();
    }

    [Fact]
    public async Task Handle_UnknownTenantTimeZone_ThrowsInvalidOperationException()
    {
        // Arrange: an unresolvable zone must surface as a server error, not silently fall back to UTC.
        _settingsProviderMock
            .Setup(p => p.GetAccountingSettingsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TenantAccountingSettings { Currency = Currency, TimeZoneId = "Not/AZone" });

        GetOrdersChartQueryHandler handler = BuildHandler();

        // Act
        Func<Task> act = () => handler.Handle(new GetOrdersChartQuery(), CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*Not/AZone*");
    }

    [Fact]
    public async Task Handle_TenantCurrencyGiven_PassesItToRepositoryAndEchoesIt()
    {
        // Arrange
        _settingsProviderMock
            .Setup(p => p.GetAccountingSettingsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TenantAccountingSettings { Currency = "USD", TimeZoneId = TenantTimeZoneId });

        GetOrdersChartQueryHandler handler = BuildHandler();

        // Act
        GetOrdersChartResponse response = await handler.Handle(new GetOrdersChartQuery(), CancellationToken.None);

        // Assert
        response.Currency.Should().Be("USD");

        _repositoryMock.Verify(
            r => r.GetDailyTotalsAsync(
                It.IsAny<DateTimeOffset>(),
                It.IsAny<DateTimeOffset>(),
                "USD",
                It.IsAny<Guid?>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_NoFacts_ReturnsZeroFilledSeriesAndZeroTotals()
    {
        // Arrange: an empty period is not an error, and the totals must not leak defaults.
        GetOrdersChartQueryHandler handler = BuildHandler();

        // Act
        GetOrdersChartResponse response = await handler.Handle(new GetOrdersChartQuery(), CancellationToken.None);

        // Assert
        response.Points.Should().OnlyContain(p => p.Quantity == 0 && p.Amount == 0m && p.OrderCount == 0);
        response.Totals.Quantity.Should().Be(0);
        response.Totals.Amount.Should().Be(0m);
        response.Totals.OrderCount.Should().Be(0);
    }

    [Fact]
    public async Task Handle_DailyTotalsGiven_FillsTheMatchingPointsAndSumsTotals()
    {
        // Arrange: the repository already resolved the tenant-local day, so the handler only has
        // to place each total into its point and sum the series.
        List<OrderDailyTotal> daily = new()
        {
            new OrderDailyTotal
            {
                Day = new DateOnly(2026, 1, 6),
                Quantity = 2,
                Amount = 201.00m,
                OrderCount = 1,
            },
            new OrderDailyTotal
            {
                Day = new DateOnly(2026, 1, 8),
                Quantity = 1,
                Amount = 0m,
                OrderCount = 1,
            },
        };

        _repositoryMock
            .Setup(r => r.GetDailyTotalsAsync(
                It.IsAny<DateTimeOffset>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<string>(),
                It.IsAny<Guid?>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyList<OrderDailyTotal>)daily);

        GetOrdersChartQueryHandler handler = BuildHandler();

        // Act
        GetOrdersChartResponse response = await handler.Handle(new GetOrdersChartQuery(), CancellationToken.None);

        // Assert
        response.Points.Should().HaveCount(7);
        response.Points[0].PeriodStart.Should().Be(new DateOnly(2026, 1, 5));
        response.Points[0].Quantity.Should().Be(0);
        response.Points[1].PeriodStart.Should().Be(new DateOnly(2026, 1, 6));
        response.Points[1].Quantity.Should().Be(2);
        response.Points[1].Amount.Should().Be(201.00m);
        response.Points[1].OrderCount.Should().Be(1);

        // A zero-amount day still counts as ordered.
        response.Points[3].PeriodStart.Should().Be(new DateOnly(2026, 1, 8));
        response.Points[3].Quantity.Should().Be(1);
        response.Points[3].Amount.Should().Be(0m);
        response.Points[3].OrderCount.Should().Be(1);

        response.Totals.Quantity.Should().Be(3);
        response.Totals.Amount.Should().Be(201.00m);
        response.Totals.OrderCount.Should().Be(2);
    }

    [Fact]
    public async Task Handle_DailyTotalsGiven_SumsTotalsAcrossTheSeries()
    {
        // Arrange: the per-day distinct order count is additive because an order has a single
        // placement date, so the handler can simply sum the daily totals.
        List<OrderDailyTotal> daily = new()
        {
            new OrderDailyTotal { Day = new DateOnly(2026, 1, 6), Quantity = 1, Amount = 100m, OrderCount = 1 },
            new OrderDailyTotal { Day = new DateOnly(2026, 1, 6), Quantity = 1, Amount = 50m, OrderCount = 0 },
        };

        _repositoryMock
            .Setup(r => r.GetDailyTotalsAsync(
                It.IsAny<DateTimeOffset>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<string>(),
                It.IsAny<Guid?>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyList<OrderDailyTotal>)daily);

        GetOrdersChartQueryHandler handler = BuildHandler();

        // Act
        GetOrdersChartResponse response = await handler.Handle(new GetOrdersChartQuery(), CancellationToken.None);

        // Assert
        response.Totals.Quantity.Should().Be(2);
        response.Totals.Amount.Should().Be(150m);
        response.Totals.OrderCount.Should().Be(1);
    }

    [Fact]
    public async Task Handle_TenantTimeZoneGiven_PassesItsIanaIdToRepository()
    {
        // Arrange: the repository resolves the local day in SQL, which needs the IANA id.
        GetOrdersChartQueryHandler handler = BuildHandler();

        // Act
        await handler.Handle(new GetOrdersChartQuery(), CancellationToken.None);

        // Assert
        _repositoryMock.Verify(
            r => r.GetDailyTotalsAsync(
                It.IsAny<DateTimeOffset>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<string>(),
                It.IsAny<Guid?>(),
                TenantTimeZoneId,
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_WeekGranularityGiven_RollsDaysUpToMondayBuckets()
    {
        // Arrange: 2026-01-05 is a Monday; the range 2026-01-08..2026-01-11 sits inside one week.
        GetOrdersChartQueryHandler handler = BuildHandler();
        GetOrdersChartQuery query = new()
        {
            From = new DateOnly(2026, 1, 8),
            To = TenantToday,
            Granularity = ChartGranularity.Week,
        };

        // Act
        GetOrdersChartResponse response = await handler.Handle(query, CancellationToken.None);

        // Assert: a partial bucket is allowed and starts before the requested from.
        response.Points.Should().ContainSingle()
            .Which.PeriodStart.Should().Be(new DateOnly(2026, 1, 5));
    }

    private GetOrdersChartQueryHandler BuildHandler()
    {
        return new GetOrdersChartQueryHandler(
            _repositoryMock.Object,
            _settingsProviderMock.Object,
            new FixedTimeProvider(PinnedUtcNow));
    }
}
