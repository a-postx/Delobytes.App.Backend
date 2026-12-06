using System;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Catalog.Application.Interfaces;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Contracts.Events;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Infrastructure.Messaging.Consumers;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Integrations.Contracts.Events;
using FluentAssertions;
using MassTransit;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Tests.Catalog;

/// <summary>
/// Catalog creates the channel with the identifier minted by Integrations, so redelivery is a no-op and
/// a confirmation is always sent — that is what heals a lost reply and activates the connection.
/// </summary>
public class ConnectionProvisioningStartedConsumerTests
{
    private readonly Mock<IChannelRepository> _channelRepo = new();
    private readonly Mock<IEventPublisher> _eventPublisher = new();

    private Channel? _addedChannel;
    private ChannelProvisionedEvent? _publishedConfirmation;

    private ConnectionProvisioningStartedConsumer CreateConsumer()
    {
        _channelRepo
            .Setup(r => r.Add(It.IsAny<Channel>()))
            .Callback<Channel>(c => _addedChannel = c);

        _channelRepo
            .Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        _eventPublisher
            .Setup(p => p.PublishAsync(It.IsAny<ChannelProvisionedEvent>(), It.IsAny<CancellationToken>()))
            .Callback<ChannelProvisionedEvent, CancellationToken>((e, _) => _publishedConfirmation = e)
            .Returns(Task.CompletedTask);

        return new ConnectionProvisioningStartedConsumer(
            _channelRepo.Object,
            _eventPublisher.Object,
            NullLogger<ConnectionProvisioningStartedConsumer>.Instance);
    }

    private void SetupExistingChannel(Channel? channel)
    {
        _channelRepo
            .Setup(r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(channel);
    }

    private static ConnectionProvisioningStartedEvent BuildEvent()
    {
        return new ConnectionProvisioningStartedEvent
        {
            ConnectionId = Guid.NewGuid(),
            ChannelId = Guid.NewGuid(),
            SystemChannelTemplateId = Guid.NewGuid(),
            TemplateCode = "ozon",
            ChannelName = "Ozon",
        };
    }

    private static ConsumeContext<ConnectionProvisioningStartedEvent> CreateContext(
        ConnectionProvisioningStartedEvent message)
    {
        Mock<ConsumeContext<ConnectionProvisioningStartedEvent>> context = new();
        context.SetupGet(c => c.Message).Returns(message);
        context.SetupGet(c => c.CancellationToken).Returns(CancellationToken.None);

        return context.Object;
    }

    [Fact]
    public async Task Consume_ChannelMissing_CreatesItWithTheMintedIdentifier()
    {
        SetupExistingChannel(null);
        ConnectionProvisioningStartedEvent message = BuildEvent();

        await CreateConsumer().Consume(CreateContext(message));

        _addedChannel.Should().NotBeNull();
        _addedChannel!.Id.Should().Be(message.ChannelId, "the identifier is minted by Integrations");
        _addedChannel.SystemChannelTemplateId.Should().Be(message.SystemChannelTemplateId);
        _addedChannel.Code.Should().Be("ozon");
        _addedChannel.Name.Should().Be("Ozon");
        _addedChannel.IsCustom.Should().BeFalse();
        _addedChannel.IsActive.Should().BeTrue();

        _publishedConfirmation.Should().NotBeNull();
        _publishedConfirmation!.ChannelId.Should().Be(message.ChannelId);
    }

    [Fact]
    public async Task Consume_ChannelAlreadyExists_DoesNotInsertAndStillConfirms()
    {
        ConnectionProvisioningStartedEvent message = BuildEvent();
        SetupExistingChannel(new Channel
        {
            Id = message.ChannelId,
            SystemChannelTemplateId = message.SystemChannelTemplateId,
            Code = message.TemplateCode,
            Name = message.ChannelName,
            IsCustom = false,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        });

        await CreateConsumer().Consume(CreateContext(message));

        _channelRepo.Verify(
            r => r.SaveChangesAsync(It.IsAny<CancellationToken>()),
            Times.Never,
            "a redelivered request must not write again");

        _publishedConfirmation.Should().NotBeNull(
            "re-confirming is what repairs a connection whose confirmation was lost");
    }

    [Fact]
    public async Task Consume_SaveConflicts_DoesNotConfirm()
    {
        // A unique violation means either a concurrent insert of the same identifier or a channel of
        // this template that already exists under another one. Confirming could activate a connection
        // whose channel does not exist, so the message is left to the reconciler.
        SetupExistingChannel(null);
        ConnectionProvisioningStartedConsumer consumer = CreateConsumer();

        // After CreateConsumer(): it stubs the happy path, so the failure has to win the last setup.
        _channelRepo
            .Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AppException(ErrorCodes.Common.Conflict));

        Func<Task> act = () => consumer.Consume(CreateContext(BuildEvent()));

        await act.Should().NotThrowAsync("MassTransit must not retry a conflict forever");
        _publishedConfirmation.Should().BeNull();
    }
}
