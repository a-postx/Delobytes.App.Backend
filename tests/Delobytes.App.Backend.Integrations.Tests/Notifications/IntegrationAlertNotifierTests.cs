using System;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Contracts.Notifications;
using Delobytes.App.Backend.Integrations.Application.SalesChannels;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Infrastructure.Notifications;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Integrations.Tests.Notifications;

/// <summary>
/// Covers the stopped-connection alert: it must reach the tenant recipient through the outbox with a
/// purpose the dispatcher can render and a dedupe key that satisfies the column limit.
/// </summary>
public class IntegrationAlertNotifierTests
{
    private readonly Mock<ITenantAlertRecipientProvider> _recipients = new();
    private readonly Mock<IEmailOutbox> _outbox = new();
    private readonly Mock<ITenantContext> _tenantContext = new();
    private readonly FakeTimeProvider _timeProvider = new(new DateTimeOffset(2026, 12, 7, 9, 0, 0, TimeSpan.Zero));
    private EmailRequest? _captured;

    public IntegrationAlertNotifierTests()
    {
        _tenantContext.SetupGet(t => t.TenantId).Returns(Guid.NewGuid());
        _recipients
            .Setup(r => r.GetAlertRecipientAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("owner@example.com");
        _outbox
            .Setup(o => o.EnqueueAsync(It.IsAny<EmailRequest>(), It.IsAny<CancellationToken>()))
            .Callback<EmailRequest, CancellationToken>((request, _) => _captured = request)
            .Returns(Task.CompletedTask);
    }

    [Fact]
    public async Task NotifyConnectionStoppedAsync_EnqueuesRenderableAlert()
    {
        Connection connection = BuildConnection();

        await CreateNotifier().NotifyConnectionStoppedAsync(
            connection,
            ChannelAuthorizationFailure.Expired,
            "OzonOrdersImportFbo",
            "Ozon отклонил API-ключ: срок действия истёк.",
            CancellationToken.None);

        _captured.Should().NotBeNull();
        _captured!.Purpose.Should().Be(EmailPurpose.TenantAlert);
        _captured.ToEmail.Should().Be("owner@example.com");
        _captured.Data.Should().ContainKey("alertSubject");
        _captured.Data.Should().ContainKey("alertBody");
        _captured.DedupeKey.Length.Should().BeLessThanOrEqualTo(80);
        _captured.DedupeKey.Should().Contain(connection.Id.ToString("N"));
    }

    [Fact]
    public async Task NotifyConnectionStoppedAsync_NoRecipient_SkipsOutbox()
    {
        _recipients
            .Setup(r => r.GetAlertRecipientAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string?)null);

        await CreateNotifier().NotifyConnectionStoppedAsync(
            BuildConnection(),
            ChannelAuthorizationFailure.Invalid,
            "OzonOrdersImportFbs",
            "Ozon отклонил API-ключ.",
            CancellationToken.None);

        _captured.Should().BeNull();
        _outbox.Verify(o => o.EnqueueAsync(It.IsAny<EmailRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private IntegrationAlertNotifier CreateNotifier()
    {
        return new IntegrationAlertNotifier(
            _recipients.Object,
            _outbox.Object,
            _tenantContext.Object,
            _timeProvider,
            Mock.Of<ILogger<IntegrationAlertNotifier>>());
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
        };
    }
}
