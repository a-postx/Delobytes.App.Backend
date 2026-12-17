using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Integrations.Application.Commands;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Contracts.Errors;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Domain.Enums;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Integrations.Tests.Commands;

/// <summary>
/// Pausing is the only "remove" a user gets: the connection and its key stay, schedules stop, and the
/// channel with its history is untouched. There is no separate wiped-credentials state.
/// </summary>
public class PauseConnectionCommandHandlerTests
{
    private readonly Mock<IConnectionRepository> _connectionRepo = new();
    private readonly Mock<IJobScheduleRepository> _scheduleRepo = new();

    private PauseConnectionCommandHandler CreateHandler()
    {
        return new PauseConnectionCommandHandler(
            _connectionRepo.Object,
            _scheduleRepo.Object,
            NullLogger<PauseConnectionCommandHandler>.Instance,
            TimeProvider.System);
    }

    private static Connection BuildConnection(ConnectionStatus status)
    {
        return new Connection
        {
            Id = Guid.NewGuid(),
            ChannelId = Guid.NewGuid(),
            Name = "Wildberries",
            ApiKey = "some-key-123456",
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
    }

    [Fact]
    public async Task Handle_ConnectionNotFound_ThrowsAndKeepsSchedules()
    {
        SetupConnection(null);

        Func<Task> act = () => CreateHandler().Handle(
            new PauseConnectionCommand { Id = Guid.NewGuid() },
            CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(IntegrationsErrorCodes.ConnectionNotFound);

        _scheduleRepo.Verify(
            r => r.DisableForConnectionAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_ActiveConnection_BecomesInactiveAndStopsSchedules()
    {
        Connection connection = BuildConnection(ConnectionStatus.Active);
        SetupConnection(connection);
        _scheduleRepo
            .Setup(r => r.DisableForConnectionAsync(connection.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(2);

        await CreateHandler().Handle(new PauseConnectionCommand { Id = connection.Id }, CancellationToken.None);

        connection.Status.Should().Be(ConnectionStatus.Inactive);
        connection.ApiKey.Should().Be("some-key-123456", "the key is kept so resuming needs no re-entry");

        _scheduleRepo.Verify(
            r => r.DisableForConnectionAsync(connection.Id, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_AlreadyInactive_ThrowsStateConflict()
    {
        Connection connection = BuildConnection(ConnectionStatus.Inactive);
        SetupConnection(connection);

        Func<Task> act = () => CreateHandler().Handle(
            new PauseConnectionCommand { Id = connection.Id },
            CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(IntegrationsErrorCodes.ConnectionStateConflict);
    }

    [Fact]
    public async Task Handle_StillProvisioning_ThrowsStateConflict()
    {
        Connection connection = BuildConnection(ConnectionStatus.Provisioning);
        SetupConnection(connection);

        Func<Task> act = () => CreateHandler().Handle(
            new PauseConnectionCommand { Id = connection.Id },
            CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(IntegrationsErrorCodes.ConnectionStateConflict);

        _scheduleRepo.Verify(
            r => r.DisableForConnectionAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }
}
