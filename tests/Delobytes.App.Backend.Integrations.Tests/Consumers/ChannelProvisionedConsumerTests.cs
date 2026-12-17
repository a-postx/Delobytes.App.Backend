using System;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Catalog.Contracts.Events;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Contracts.Events;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Domain.Enums;
using Delobytes.App.Backend.Integrations.Infrastructure.Messaging.Consumers;
using FluentAssertions;
using MassTransit;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Integrations.Tests.Consumers;

/// <summary>
/// The confirmation arrives asynchronously. Activating on it — and publishing the pre-existing
/// ConnectionCreatedEvent only here — is what keeps imports from running before the channel exists.
/// </summary>
public class ChannelProvisionedConsumerTests
{
    private readonly Mock<IConnectionRepository> _connectionRepo = new();
    private readonly Mock<IEventPublisher> _eventPublisher = new();

    private ConnectionCreatedEvent? _createdEvent;

    private ChannelProvisionedConsumer CreateConsumer()
    {
        _connectionRepo
            .Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        _eventPublisher
            .Setup(p => p.PublishAsync(It.IsAny<ConnectionCreatedEvent>(), It.IsAny<CancellationToken>()))
            .Callback<ConnectionCreatedEvent, CancellationToken>((e, _) => _createdEvent = e)
            .Returns(Task.CompletedTask);

        return new ChannelProvisionedConsumer(
            _connectionRepo.Object,
            _eventPublisher.Object,
            NullLogger<ChannelProvisionedConsumer>.Instance,
            TimeProvider.System);
    }

    private static Connection BuildConnection(ConnectionStatus status)
    {
        return new Connection
        {
            Id = Guid.NewGuid(),
            ChannelId = Guid.NewGuid(),
            SystemChannelTemplateId = Guid.NewGuid(),
            Name = "Wildberries",
            ApiKey = "key-123456",
            Status = status,
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }

    private void SetupConnection(Connection? connection)
    {
        _connectionRepo
            .Setup(r => r.FindByChannelIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(connection);
    }

    private static ConsumeContext<ChannelProvisionedEvent> CreateContext(Guid channelId)
    {
        Mock<ConsumeContext<ChannelProvisionedEvent>> context = new();
        context.SetupGet(c => c.Message).Returns(new ChannelProvisionedEvent { ChannelId = channelId });
        context.SetupGet(c => c.CancellationToken).Returns(CancellationToken.None);

        return context.Object;
    }

    [Fact]
    public async Task Consume_ProvisioningConnection_BecomesActiveAndStartsSchedules()
    {
        Connection connection = BuildConnection(ConnectionStatus.Provisioning);
        SetupConnection(connection);
        ChannelProvisionedConsumer consumer = CreateConsumer();

        await consumer.Consume(CreateContext(connection.ChannelId));

        connection.Status.Should().Be(ConnectionStatus.Active);

        _createdEvent.Should().NotBeNull();
        _createdEvent!.ConnectionId.Should().Be(connection.Id);
        _createdEvent.ChannelId.Should().Be(connection.ChannelId);
        _createdEvent.SystemChannelTemplateId.Should().Be(connection.SystemChannelTemplateId);
    }

    [Fact]
    public async Task Consume_AlreadyActiveConnection_DoesNotSaveAgainButRepublishes()
    {
        Connection connection = BuildConnection(ConnectionStatus.Active);
        SetupConnection(connection);
        ChannelProvisionedConsumer consumer = CreateConsumer();

        await consumer.Consume(CreateContext(connection.ChannelId));

        _connectionRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);

        _createdEvent.Should().NotBeNull(
            "a redelivered confirmation repairs a connection whose schedules were lost");
    }

    [Fact]
    public async Task Consume_UnknownChannel_Ignored()
    {
        SetupConnection(null);
        ChannelProvisionedConsumer consumer = CreateConsumer();

        await consumer.Consume(CreateContext(Guid.NewGuid()));

        _createdEvent.Should().BeNull();
    }
}
