using Delobytes.App.Backend.Billing.Application.Models;
using Delobytes.App.Backend.Billing.Application.Queries;
using Delobytes.App.Backend.Contracts.Tenancy;
using Delobytes.Testing;
using FluentAssertions;
using Moq;

namespace Delobytes.App.Backend.Tests.Application.Billing;

/// <summary>
/// Tests for GetTenantUsageQueryHandler: period boundaries, metric aggregation and limit flags.
/// </summary>
public sealed class GetTenantUsageQueryHandlerTests
{
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Handle_AggregatesProvidersAndComputesOverLimitFlags()
    {
        Mock<ITenantEntitlementsProvider> entitlementsProvider = new Mock<ITenantEntitlementsProvider>();
        entitlementsProvider
            .Setup(provider => provider.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TenantEntitlements
            {
                MaxConnections = 2,
                MaxUsers = 5,
                MaxSkus = 10,
                MaxOrdersPerPeriod = 100,
                MaxBackgroundJobsParallelism = 1,
            });

        TenantUsagePeriod? observedOrdersPeriod = null;

        Mock<ITenantUsageProvider> connections = BuildProvider(TenantUsageMetric.Connections, 2);
        Mock<ITenantUsageProvider> users = BuildProvider(TenantUsageMetric.Users, 6);
        Mock<ITenantUsageProvider> skus = BuildProvider(TenantUsageMetric.Skus, 4);
        Mock<ITenantUsageProvider> orders = BuildProvider(TenantUsageMetric.Orders, 101);
        orders
            .Setup(provider => provider.GetUsageAsync(It.IsAny<TenantUsagePeriod>(), It.IsAny<CancellationToken>()))
            .Callback<TenantUsagePeriod, CancellationToken>((period, _) => observedOrdersPeriod = period)
            .ReturnsAsync(101);

        GetTenantUsageQueryHandler handler = new GetTenantUsageQueryHandler(
            entitlementsProvider.Object,
            new[]
            {
                connections.Object,
                users.Object,
                skus.Object,
                orders.Object,
            },
            new FixedTimeProvider(Now));

        GetTenantUsageResponse response = await handler.Handle(new GetTenantUsageQuery(), CancellationToken.None);

        DateTimeOffset expectedStart = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        response.PeriodStart.Should().Be(expectedStart);
        response.PeriodEnd.Should().Be(expectedStart.AddMonths(1));
        observedOrdersPeriod.Should().Be(new TenantUsagePeriod(expectedStart, expectedStart.AddMonths(1)));

        response.Connections.Used.Should().Be(2);
        response.Connections.Limit.Should().Be(2);
        response.Connections.IsOverLimit.Should().BeFalse();

        response.Users.Used.Should().Be(6);
        response.Users.Limit.Should().Be(5);
        response.Users.IsOverLimit.Should().BeTrue();

        response.Skus.Used.Should().Be(4);
        response.Skus.Limit.Should().Be(10);
        response.Skus.IsOverLimit.Should().BeFalse();

        response.Orders.Used.Should().Be(101);
        response.Orders.Limit.Should().Be(100);
        response.Orders.IsOverLimit.Should().BeTrue();
    }

    [Fact]
    public async Task Handle_WithoutProviderForMetric_ReturnsZeroUsage()
    {
        Mock<ITenantEntitlementsProvider> entitlementsProvider = new Mock<ITenantEntitlementsProvider>();
        entitlementsProvider
            .Setup(provider => provider.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TenantEntitlements { MaxConnections = 1 });

        GetTenantUsageQueryHandler handler = new GetTenantUsageQueryHandler(
            entitlementsProvider.Object,
            new[]
            {
                BuildProvider(TenantUsageMetric.Connections, 1).Object,
            },
            new FixedTimeProvider(Now));

        GetTenantUsageResponse response = await handler.Handle(new GetTenantUsageQuery(), CancellationToken.None);

        response.Connections.Used.Should().Be(1);
        response.Users.Used.Should().Be(0);
        response.Users.Limit.Should().BeNull();
        response.Users.IsOverLimit.Should().BeFalse();
        response.Skus.Used.Should().Be(0);
        response.Orders.Used.Should().Be(0);
    }

    private static Mock<ITenantUsageProvider> BuildProvider(TenantUsageMetric metric, long value)
    {
        Mock<ITenantUsageProvider> provider = new Mock<ITenantUsageProvider>();
        provider.SetupGet(item => item.Metric).Returns(metric);
        provider
            .Setup(item => item.GetUsageAsync(It.IsAny<TenantUsagePeriod>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(value);
        return provider;
    }
}
