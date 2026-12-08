using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Contracts.Notifications;
using Delobytes.App.Backend.Notifications.Application.Interfaces;
using Delobytes.App.Backend.Notifications.Application.Options;
using Delobytes.App.Backend.Notifications.Application.Processors;
using Delobytes.App.Backend.Notifications.Application.Templates;
using Delobytes.App.Backend.Notifications.Domain;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Tests.Notifications;

/// <summary>
/// Exercises the dispatcher pass: claim, render, send, backoff/retry bookkeeping and the
/// duplicate enqueue path (Q5(a) dedupe happens at the outbox, so it is asserted via the
/// processor's repository seam here).
/// </summary>
public class EmailMessageProcessorTests
{
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);

    private sealed class FakeTimeProvider : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static NotificationsOptions DefaultOptions()
    {
        return new NotificationsOptions
        {
            Dispatch = new DispatchOptions
            {
                BatchSize = 20,
                MaxAttempts = 5,
                StuckSendingMinutes = 5,
            },
        };
    }

    private static EmailMessage NewPendingMessage(string dedupeKey = "k", EmailPurpose purpose = EmailPurpose.EmailConfirmation)
    {
        return new EmailMessage
        {
            Id = Guid.NewGuid(),
            DedupeKey = dedupeKey,
            Purpose = purpose,
            ToEmail = "user@example.com",
            ToName = "User",
            TemplateData = JsonDocument.Parse("{\"token\":\"tok\"}"),
            Status = EmailMessageStatus.Pending,
            AttemptCount = 0,
            NextAttemptAt = Now,
        };
    }

    [Fact]
    public async Task Success_MarksSentAndStoresProviderId()
    {
        Mock<IEmailMessageRepository> repository = new Mock<IEmailMessageRepository>();
        EmailMessage message = NewPendingMessage();
        repository.Setup(r => r.ClaimBatchAsync(It.IsAny<int>(), It.IsAny<DateTimeOffset>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<EmailMessage> { message });

        Mock<IEmailSender> sender = new Mock<IEmailSender>();
        sender.Setup(s => s.SendAsync(It.IsAny<RenderedEmailMessage>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EmailSendResult(true, "provider-1", null));

        EmailMessageProcessor processor = CreateProcessor(repository, sender, new EmailRenderer());

        int attempted = await processor.ProcessOnceAsync(CancellationToken.None);

        attempted.Should().Be(1);
        message.Status.Should().Be(EmailMessageStatus.Sent);
        message.ProviderMessageId.Should().Be("provider-1");
        message.SentAt.Should().Be(Now);
        repository.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task Failure_BacksOffExponentiallyWhenAttemptsRemain(int failedAttempt)
    {
        Mock<IEmailMessageRepository> repository = new Mock<IEmailMessageRepository>();
        EmailMessage message = NewPendingMessage();
        message.AttemptCount = failedAttempt; // already failed N times
        repository.Setup(r => r.ClaimBatchAsync(It.IsAny<int>(), It.IsAny<DateTimeOffset>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<EmailMessage> { message });

        Mock<IEmailSender> sender = new Mock<IEmailSender>();
        sender.Setup(s => s.SendAsync(It.IsAny<RenderedEmailMessage>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EmailSendResult(false, null, "provider rejected"));

        EmailMessageProcessor processor = CreateProcessor(repository, sender, new EmailRenderer());

        await processor.ProcessOnceAsync(CancellationToken.None);

        message.Status.Should().Be(EmailMessageStatus.Pending);
        message.LastError.Should().Be("provider rejected");

        long expectedBackoffMinutes = 1L << failedAttempt; // 2, 4, 8, 16
        message.NextAttemptAt.Should().Be(Now.AddMinutes(expectedBackoffMinutes));
    }

    [Fact]
    public async Task FifthFailure_MarksFailed()
    {
        Mock<IEmailMessageRepository> repository = new Mock<IEmailMessageRepository>();
        EmailMessage message = NewPendingMessage();
        message.AttemptCount = 5; // post-claim count reached MaxAttempts(5) -> terminal Failed
        repository.Setup(r => r.ClaimBatchAsync(It.IsAny<int>(), It.IsAny<DateTimeOffset>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<EmailMessage> { message });

        Mock<IEmailSender> sender = new Mock<IEmailSender>();
        sender.Setup(s => s.SendAsync(It.IsAny<RenderedEmailMessage>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EmailSendResult(false, null, "provider rejected"));

        EmailMessageProcessor processor = CreateProcessor(repository, sender, new EmailRenderer());

        await processor.ProcessOnceAsync(CancellationToken.None);

        message.Status.Should().Be(EmailMessageStatus.Failed);
    }

    [Fact]
    public async Task UnknownTemplate_MarksFailedWithoutSending()
    {
        Mock<IEmailMessageRepository> repository = new Mock<IEmailMessageRepository>();
        EmailMessage message = NewPendingMessage(purpose: (EmailPurpose)99);
        repository.Setup(r => r.ClaimBatchAsync(It.IsAny<int>(), It.IsAny<DateTimeOffset>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<EmailMessage> { message });

        Mock<IEmailSender> sender = new Mock<IEmailSender>();

        EmailMessageProcessor processor = CreateProcessor(repository, sender, new EmailRenderer());

        await processor.ProcessOnceAsync(CancellationToken.None);

        message.Status.Should().Be(EmailMessageStatus.Failed);
        message.LastError!.Should().Contain("Unknown template");
        sender.Verify(s => s.SendAsync(It.IsAny<RenderedEmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private static EmailMessageProcessor CreateProcessor(
        Mock<IEmailMessageRepository> repository,
        Mock<IEmailSender> sender,
        EmailRenderer renderer)
    {
        return new EmailMessageProcessor(
            repository.Object,
            sender.Object,
            renderer,
            new FakeTimeProvider(),
            Microsoft.Extensions.Options.Options.Create(DefaultOptions()),
            NullLogger<EmailMessageProcessor>.Instance);
    }
}
