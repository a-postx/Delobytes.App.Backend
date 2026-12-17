using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Application.Models;
using Delobytes.App.Backend.Integrations.Contracts.Events;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Domain.Enums;
using Delobytes.App.Backend.Integrations.Infrastructure.BackgroundServices;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Integrations.Tests.BackgroundServices;

/// <summary>
/// The reconciler is the compensation for the missing transactional outbox: it re-derives the
/// provisioning event from the table, republishes stale rows and fails the ones that never converged.
/// </summary>
public class ConnectionProvisioningReconcilerTests
{
    private readonly Mock<IConnectionRepository> _connectionRepo = new();
    private readonly Mock<IEventPublisher> _eventPublisher = new();
    private readonly StubTenantContextSetter _tenantContext = new();

    private ConnectionProvisioningStartedEvent? _publishedEvent;
    private Guid? _tenantAtPublish;

    private ConnectionProvisioningReconciler CreateReconciler()
    {
        _connectionRepo
            .Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        _eventPublisher
            .Setup(p => p.PublishAsync(It.IsAny<ConnectionProvisioningStartedEvent>(), It.IsAny<CancellationToken>()))
            .Callback<ConnectionProvisioningStartedEvent, CancellationToken>((e, _) =>
            {
                _publishedEvent = e;
                _tenantAtPublish = _tenantContext.TenantId;
            })
            .Returns(Task.CompletedTask);

        ServiceCollection services = new ServiceCollection();
        services.AddSingleton(_connectionRepo.Object);
        services.AddSingleton(_eventPublisher.Object);
        services.AddSingleton<ITenantContextSetter>(_tenantContext);

        ServiceProvider provider = services.BuildServiceProvider();

        return new ConnectionProvisioningReconciler(
            provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<ConnectionProvisioningReconciler>.Instance,
            TimeProvider.System);
    }

    private void SetupStaleRows(params StaleProvisioningConnection[] rows)
    {
        _connectionRepo
            .Setup(r => r.GetStaleProvisioningAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<StaleProvisioningConnection>(rows));
    }

    private static Connection BuildProvisioningConnection(DateTimeOffset createdAt)
    {
        return new Connection
        {
            Id = Guid.NewGuid(),
            ChannelId = Guid.NewGuid(),
            SystemChannelTemplateId = Guid.NewGuid(),
            Name = "Ozon",
            ApiKey = "some-key-123456",
            Status = ConnectionStatus.Provisioning,
            CreatedAt = createdAt,
        };
    }

    [Fact]
    public async Task Sweep_RepublishesFreshStaleRowUnderItsTenant()
    {
        Connection connection = BuildProvisioningConnection(DateTimeOffset.UtcNow.AddMinutes(-1));
        Guid tenantId = Guid.NewGuid();

        SetupStaleRows(new StaleProvisioningConnection
        {
            TenantId = tenantId,
            Connection = connection,
            TemplateCode = "ozon",
        });

        await CreateReconciler().SweepAsync(CancellationToken.None);

        _publishedEvent.Should().NotBeNull();
        _publishedEvent!.ConnectionId.Should().Be(connection.Id);
        _publishedEvent.ChannelId.Should().Be(connection.ChannelId);
        _publishedEvent.TemplateCode.Should().Be("ozon");

        _tenantAtPublish.Should().Be(tenantId, "the publish filter takes the header from the ambient tenant");
        _tenantContext.TenantId.Should().BeNull("the sweep must not leak the tenant to the next row");

        connection.Status.Should().Be(ConnectionStatus.Provisioning);
        connection.UpdatedAt.Should().NotBeNull("the republish is stamped so the next sweep waits an interval");

        _connectionRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Sweep_RowOlderThanTenMinutes_IsFailedAndKeyWiped()
    {
        Connection connection = BuildProvisioningConnection(DateTimeOffset.UtcNow.AddMinutes(-11));

        SetupStaleRows(new StaleProvisioningConnection
        {
            TenantId = Guid.NewGuid(),
            Connection = connection,
            TemplateCode = "ozon",
        });

        await CreateReconciler().SweepAsync(CancellationToken.None);

        connection.Status.Should().Be(ConnectionStatus.Failed);
        connection.ApiKey.Should().BeEmpty("no channel exists, so the credential must not be kept");
        connection.UpdatedAt.Should().NotBeNull();

        _publishedEvent.Should().BeNull("a failed row is not retried again");
        _connectionRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Sweep_NoStaleRows_DoesNothing()
    {
        SetupStaleRows();

        await CreateReconciler().SweepAsync(CancellationToken.None);

        _publishedEvent.Should().BeNull();
        _tenantContext.TenantId.Should().BeNull();
        _connectionRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }
}

internal sealed class StubTenantContextSetter : ITenantContextSetter, ITenantContext
{
    public Guid? TenantId { get; private set; }

    public void SetTenantId(Guid? tenantId)
    {
        TenantId = tenantId;
    }

    public void Clear()
    {
        TenantId = null;
    }
}
