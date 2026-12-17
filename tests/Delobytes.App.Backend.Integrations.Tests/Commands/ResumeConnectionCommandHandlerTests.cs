using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Integrations.Application.Commands;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Contracts.Errors;
using Delobytes.App.Backend.Integrations.Contracts.Events;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Domain.Enums;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Integrations.Tests.Commands;

/// <summary>
/// Resuming a paused connection reuses the stored key, so the A → B → A scenario is one click. A
/// connection whose channel never appeared is re-provisioned instead of being marked active.
/// </summary>
public class ResumeConnectionCommandHandlerTests
{
    private readonly Mock<IConnectionRepository> _connectionRepo = new();
    private readonly Mock<IJobScheduleRepository> _scheduleRepo = new();
    private readonly Mock<IEventPublisher> _eventPublisher = new();

    private ConnectionProvisioningStartedEvent? _provisioningEvent;
    private ConnectionCreatedEvent? _createdEvent;

    private ResumeConnectionCommandHandler CreateHandler()
    {
        return new ResumeConnectionCommandHandler(
            _connectionRepo.Object,
            _scheduleRepo.Object,
            _eventPublisher.Object,
            NullLogger<ResumeConnectionCommandHandler>.Instance,
            TimeProvider.System);
    }

    private static Connection BuildConnection(ConnectionStatus status)
    {
        SystemChannelTemplate template = new SystemChannelTemplate
        {
            Id = Guid.NewGuid(),
            Code = "wildberries",
            DisplayName = "Wildberries",
            ApiBaseUrl = "https://api.example.test",
            ApiVersion = "v1",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        return new Connection
        {
            Id = Guid.NewGuid(),
            ChannelId = Guid.NewGuid(),
            SystemChannelTemplateId = template.Id,
            SystemChannelTemplate = template,
            Name = "Wildberries",
            ApiKey = "stored-key-123456",
            Status = status,
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }

    private void SetupConnection(Connection? connection)
    {
        _connectionRepo
            .Setup(r => r.FindByIdWithTemplateAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(connection);

        _connectionRepo
            .Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        _eventPublisher
            .Setup(p => p.PublishAsync(It.IsAny<ConnectionProvisioningStartedEvent>(), It.IsAny<CancellationToken>()))
            .Callback<ConnectionProvisioningStartedEvent, CancellationToken>((e, _) => _provisioningEvent = e)
            .Returns(Task.CompletedTask);

        _eventPublisher
            .Setup(p => p.PublishAsync(It.IsAny<ConnectionCreatedEvent>(), It.IsAny<CancellationToken>()))
            .Callback<ConnectionCreatedEvent, CancellationToken>((e, _) => _createdEvent = e)
            .Returns(Task.CompletedTask);
    }

    [Fact]
    public async Task Handle_ConnectionNotFound_Throws()
    {
        SetupConnection(null);

        Func<Task> act = () => CreateHandler().Handle(
            new ResumeConnectionCommand { Id = Guid.NewGuid() },
            CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(IntegrationsErrorCodes.ConnectionNotFound);
    }

    [Fact]
    public async Task Handle_AlreadyActive_DoesNothing()
    {
        Connection connection = BuildConnection(ConnectionStatus.Active);
        SetupConnection(connection);

        await CreateHandler().Handle(new ResumeConnectionCommand { Id = connection.Id }, CancellationToken.None);

        // Idempotent: a second click after a lost response must not fail or double-publish.
        _connectionRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        _scheduleRepo.Verify(
            r => r.EnableForConnectionAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
        _provisioningEvent.Should().BeNull();
    }

    [Fact]
    public async Task Handle_StillProvisioning_ThrowsStateConflict()
    {
        Connection connection = BuildConnection(ConnectionStatus.Provisioning);
        SetupConnection(connection);

        Func<Task> act = () => CreateHandler().Handle(
            new ResumeConnectionCommand { Id = connection.Id },
            CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(IntegrationsErrorCodes.ConnectionStateConflict);
    }

    [Fact]
    public async Task Handle_InactiveConnection_BecomesActiveAndStartsSchedules()
    {
        Connection connection = BuildConnection(ConnectionStatus.Inactive);
        SetupConnection(connection);
        _scheduleRepo
            .Setup(r => r.EnableForConnectionAsync(connection.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(3);

        await CreateHandler().Handle(new ResumeConnectionCommand { Id = connection.Id }, CancellationToken.None);

        connection.Status.Should().Be(ConnectionStatus.Active);

        _scheduleRepo.Verify(
            r => r.EnableForConnectionAsync(connection.Id, It.IsAny<CancellationToken>()),
            Times.Once);

        _createdEvent.Should().NotBeNull("the provisioner re-adds schedules that were never created");
        _createdEvent!.ConnectionId.Should().Be(connection.Id);
        _provisioningEvent.Should().BeNull("the channel already exists, so nothing has to be provisioned");
    }

    [Fact]
    public async Task Handle_FailedConnection_IsReProvisionedInsteadOfActivated()
    {
        Connection connection = BuildConnection(ConnectionStatus.Failed);
        SetupConnection(connection);

        await CreateHandler().Handle(new ResumeConnectionCommand { Id = connection.Id }, CancellationToken.None);

        connection.Status.Should().Be(ConnectionStatus.Provisioning);

        _provisioningEvent.Should().NotBeNull();
        _provisioningEvent!.ChannelId.Should().Be(connection.ChannelId);
        _provisioningEvent.TemplateCode.Should().Be("wildberries");

        _scheduleRepo.Verify(
            r => r.EnableForConnectionAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
        _createdEvent.Should().BeNull();
    }

    [Fact]
    public async Task Handle_CredentialsRejected_ThrowsStateConflict()
    {
        Connection connection = BuildConnection(ConnectionStatus.CredentialsRejected);
        SetupConnection(connection);

        Func<Task> act = () => CreateHandler().Handle(
            new ResumeConnectionCommand { Id = connection.Id },
            CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(IntegrationsErrorCodes.ConnectionStateConflict);

        connection.Status.Should().Be(ConnectionStatus.CredentialsRejected);
        _scheduleRepo.Verify(
            r => r.EnableForConnectionAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }
}
