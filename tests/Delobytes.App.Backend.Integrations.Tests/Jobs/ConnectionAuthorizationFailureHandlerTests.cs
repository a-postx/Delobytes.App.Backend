using System;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Application.Jobs;
using Delobytes.App.Backend.Integrations.Application.SalesChannels;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Domain.Enums;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Integrations.Tests.Jobs;

/// <summary>
/// Covers the decision to stop a connection after the channel rejected its credentials: an expired
/// key is retried once and stops the connection only when the next answer repeats it, a revoked key
/// stops it at once, and a partial rejection leaves it running.
/// </summary>
public class ConnectionAuthorizationFailureHandlerTests
{
    private readonly Mock<IConnectionRepository> _connections = new();
    private readonly Mock<IIntegrationAlertNotifier> _alerts = new();
    private readonly FakeTimeProvider _timeProvider = new(new DateTimeOffset(2026, 12, 7, 9, 0, 0, TimeSpan.Zero));

    public ConnectionAuthorizationFailureHandlerTests()
    {
        _connections
            .Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        _alerts
            .Setup(a => a.NotifyConnectionStoppedAsync(
                It.IsAny<Connection>(),
                It.IsAny<ChannelAuthorizationFailure>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
    }

    [Fact]
    public async Task HandleAsync_FirstExpiredRejection_FailsTheRunAndKeepsConnectionRunning()
    {
        Connection connection = BuildConnection();
        ChannelAuthorizationException exception = ExpiredKey();

        await CreateHandler().HandleAsync(connection, exception, "OzonOrdersImportFbo", CancellationToken.None);

        connection.Status.Should().Be(
            ConnectionStatus.Active,
            "one expiry answer may be the channel's own fault, so the next schedule gets a chance");
        connection.ConsecutiveCredentialRejections.Should().Be(1);
        connection.UpdatedAt.Should().Be(_timeProvider.GetUtcNow());
        _connections.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        _alerts.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task HandleAsync_SecondExpiredRejectionInARow_StopsConnectionAndAlerts()
    {
        Connection connection = BuildConnection();
        connection.ConsecutiveCredentialRejections = 1;
        ChannelAuthorizationException exception = ExpiredKey();

        await CreateHandler().HandleAsync(connection, exception, "OzonOrdersImportFbs", CancellationToken.None);

        connection.Status.Should().Be(ConnectionStatus.CredentialsRejected);
        connection.ConsecutiveCredentialRejections.Should().Be(2);
        connection.UpdatedAt.Should().Be(_timeProvider.GetUtcNow());
        _connections.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        _alerts.Verify(a => a.NotifyConnectionStoppedAsync(
            connection,
            ChannelAuthorizationFailure.Expired,
            "OzonOrdersImportFbs",
            exception.Message,
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task HandleAsync_RevokedKey_StopsConnectionOnTheFirstRejection()
    {
        Connection connection = BuildConnection();
        ChannelAuthorizationException exception = new(
            ChannelAuthorizationFailure.Invalid,
            403,
            "Api-Key is deactivated",
            "Ozon отклонил API-ключ: ключ недействителен.");

        await CreateHandler().HandleAsync(connection, exception, "OzonOrdersImportFbo", CancellationToken.None);

        connection.Status.Should().Be(
            ConnectionStatus.CredentialsRejected,
            "a revoked key does not come back on its own, so there is nothing to wait for");
        _connections.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        _alerts.Verify(a => a.NotifyConnectionStoppedAsync(
            connection,
            ChannelAuthorizationFailure.Invalid,
            "OzonOrdersImportFbo",
            exception.Message,
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task HandleAsync_MissingRole_LeavesConnectionRunning()
    {
        Connection connection = BuildConnection();
        ChannelAuthorizationException exception = new(
            ChannelAuthorizationFailure.RoleMissing,
            403,
            "Api-Key is missing a required role for a method",
            "Ozon отклонил запрос: у API-ключа нет прав.");

        await CreateHandler().HandleAsync(connection, exception, "OzonOrdersImportFbo", CancellationToken.None);

        connection.Status.Should().Be(ConnectionStatus.Active);
        connection.ConsecutiveCredentialRejections.Should().Be(
            0,
            "a role that only some methods need is not an answer about the key itself");
        _connections.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        _alerts.Verify(a => a.NotifyConnectionStoppedAsync(
            It.IsAny<Connection>(),
            It.IsAny<ChannelAuthorizationFailure>(),
            It.IsAny<string>(),
            It.IsAny<string>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task HandleAsync_ConnectionAlreadyStopped_DoesNothing()
    {
        Connection connection = BuildConnection();
        connection.Status = ConnectionStatus.Inactive;
        ChannelAuthorizationException exception = new(
            ChannelAuthorizationFailure.Invalid,
            403,
            "Api-Key is deactivated",
            "Ozon отклонил API-ключ: ключ недействителен.");

        await CreateHandler().HandleAsync(connection, exception, "OzonOrdersImportFbs", CancellationToken.None);

        connection.Status.Should().Be(ConnectionStatus.Inactive);
        _connections.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        _alerts.VerifyNoOtherCalls();
    }

    private ConnectionAuthorizationFailureHandler CreateHandler()
    {
        return new ConnectionAuthorizationFailureHandler(
            _connections.Object,
            _alerts.Object,
            _timeProvider,
            Mock.Of<ILogger<ConnectionAuthorizationFailureHandler>>());
    }

    private static ChannelAuthorizationException ExpiredKey()
    {
        return new(
            ChannelAuthorizationFailure.Expired,
            403,
            "Api-key has expired",
            "Ozon отклонил API-ключ: срок действия истёк.");
    }

    private static Connection BuildConnection()
    {
        return new Connection
        {
            Id = Guid.NewGuid(),
            ChannelId = Guid.NewGuid(),
            SystemChannelTemplateId = Guid.NewGuid(),
            Name = "Ozon",
            ApiKey = "key",
            Status = ConnectionStatus.Active,
        };
    }
}
