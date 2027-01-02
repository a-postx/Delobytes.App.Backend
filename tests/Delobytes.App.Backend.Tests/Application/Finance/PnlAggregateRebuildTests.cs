using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Finance.Application.Aggregation;
using Delobytes.App.Backend.Finance.Application.Models;
using Delobytes.App.Backend.Finance.Contracts.Events;
using Delobytes.App.Backend.Finance.Domain.Entities;
using Delobytes.App.Backend.Finance.Infrastructure.Aggregation;
using Delobytes.App.Backend.Finance.Infrastructure.Messaging.Consumers;
using Delobytes.App.Backend.Tests.Application.Finance.Fakes;
using Delobytes.Testing;
using FluentAssertions;
using MassTransit;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Delobytes.App.Backend.Tests.Application.Finance;

public class PnlAggregateRebuildTests
{
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 8, 3, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Rebuilder_FoldsSourceRowsAndReplacesStoredAggregates()
    {
        InMemoryPnlAggregateStore store = new();
        store.SourceAggregates.Add(new PnlDailyAggregate
        {
            ChannelId = Guid.NewGuid(),
            PeriodDate = new DateOnly(2026, 5, 10),
            Currency = "RUB",
            Lines = 2,
            RevenueAmount = 1000m,
            NetRevenueAmount = 900m,
            Margin = 400m,
        });
        store.SourceTaxBuckets.Add(new PnlDailyTaxBucketData
        {
            PeriodDate = new DateOnly(2026, 5, 10),
            ChannelId = Guid.NewGuid(),
            Currency = "RUB",
            UsnRatePercent = 6m,
            VatRatePercent = 0m,
            Lines = 2,
            RevenueAmount = 1000m,
            UsnAmount = 60m,
        });

        PnlAggregateRebuilder rebuilder = new(
            store,
            PnlTestData.SettingsProvider().Object,
            new FixedTimeProvider(Now),
            NullLogger<PnlAggregateRebuilder>.Instance);

        await rebuilder.RebuildAsync(new DateOnly(2026, 5, 10), new DateOnly(2026, 5, 10), CancellationToken.None);

        store.ReplaceCalls.Should().Be(1);
        store.LastFrom.Should().Be(new DateOnly(2026, 5, 10));
        store.LastTo.Should().Be(new DateOnly(2026, 5, 10));
        store.StoredAggregates.Should().ContainSingle();
        store.StoredAggregates[0].RevenueAmount.Should().Be(1000m);
        store.StoredAggregates[0].Lines.Should().Be(2);
        store.StoredAggregates[0].Id.Should().NotBeEmpty();
        store.StoredAggregates[0].UpdatedAt.Should().Be(Now);
        store.StoredTaxBuckets.Should().ContainSingle();
        store.StoredTaxBuckets[0].Currency.Should().Be("RUB");
        store.StoredTaxBuckets[0].UsnAmount.Should().Be(60m);
    }

    [Fact]
    public async Task Rebuilder_SplitsALongRangeIntoMonths()
    {
        InMemoryPnlAggregateStore store = new();
        store.SourceAggregates.Add(new PnlDailyAggregate
        {
            ChannelId = Guid.NewGuid(),
            PeriodDate = new DateOnly(2026, 5, 10),
            Currency = "RUB",
            Lines = 1,
        });
        store.SourceAggregates.Add(new PnlDailyAggregate
        {
            ChannelId = Guid.NewGuid(),
            PeriodDate = new DateOnly(2026, 6, 10),
            Currency = "RUB",
            Lines = 1,
        });

        PnlAggregateRebuilder rebuilder = new(
            store,
            PnlTestData.SettingsProvider().Object,
            new FixedTimeProvider(Now),
            NullLogger<PnlAggregateRebuilder>.Instance);

        await rebuilder.RebuildAsync(new DateOnly(2026, 5, 1), new DateOnly(2026, 6, 30), CancellationToken.None);

        store.ReplaceCalls.Should().Be(2);
        store.StoredAggregates.Should().HaveCount(2);
    }

    [Fact]
    public async Task Queue_MergesOverlappingRangesPerTenant()
    {
        PnlAggregateRebuildQueue queue = new();
        Guid tenant = Guid.NewGuid();
        Guid otherTenant = Guid.NewGuid();

        queue.Enqueue(tenant, new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 10));
        queue.Enqueue(tenant, new DateOnly(2026, 5, 5), new DateOnly(2026, 5, 20));
        queue.Enqueue(tenant, new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 5));
        queue.Enqueue(otherTenant, new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 2));

        IReadOnlyList<PnlAggregateRebuildRange> tasks = await queue.DequeueAllAsync(CancellationToken.None);

        tasks.Where(task => task.TenantId == tenant).Should().HaveCount(2);
        tasks.Where(task => task.TenantId == tenant).Should().Contain(task =>
            task.From == new DateOnly(2026, 5, 1) && task.To == new DateOnly(2026, 5, 20));
        tasks.Should().Contain(task =>
            task.TenantId == otherTenant
            && task.From == new DateOnly(2026, 5, 1)
            && task.To == new DateOnly(2026, 5, 2));
    }

    [Fact]
    public async Task Consumer_EnqueuesTheEventRangeForTheMessageTenant()
    {
        PnlAggregateRebuildQueue queue = new();
        Guid tenantId = Guid.NewGuid();
        Mock<ITenantContext> tenantContext = new();
        tenantContext.SetupGet(context => context.TenantId).Returns(tenantId);

        PnlUpdatedEventConsumer consumer = new(
            queue,
            tenantContext.Object,
            NullLogger<PnlUpdatedEventConsumer>.Instance);

        Mock<ConsumeContext<PnlUpdatedEvent>> context = new();
        context.SetupGet(item => item.Message).Returns(new PnlUpdatedEvent
        {
            From = new DateOnly(2026, 5, 1),
            To = new DateOnly(2026, 5, 31),
            OccurredAt = Now,
        });
        context.SetupGet(item => item.CancellationToken).Returns(CancellationToken.None);

        await consumer.Consume(context.Object);

        IReadOnlyList<PnlAggregateRebuildRange> tasks = await queue.DequeueAllAsync(CancellationToken.None);
        PnlAggregateRebuildRange task = tasks.Should().ContainSingle().Subject;
        task.TenantId.Should().Be(tenantId);
        task.From.Should().Be(new DateOnly(2026, 5, 1));
        task.To.Should().Be(new DateOnly(2026, 5, 31));
    }
}
