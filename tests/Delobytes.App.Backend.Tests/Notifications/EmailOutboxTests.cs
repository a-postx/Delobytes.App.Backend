using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Contracts.Notifications;
using Delobytes.App.Backend.Notifications.Domain;
using Delobytes.App.Backend.Notifications.Infrastructure.Outbox;
using Delobytes.App.Backend.Notifications.Infrastructure.Persistence;
using Delobytes.Testing;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Npgsql;
using Xunit;

namespace Delobytes.App.Backend.Tests.Notifications;

/// <summary>
/// Guards the outbox write: the persisted row must be renderable by the dispatcher (purpose plus
/// the derived template key), and a duplicate <c>DedupeKey</c> must be treated as success so a
/// repeated enqueue is idempotent.
/// </summary>
public class EmailOutboxTests
{
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// The in-memory provider cannot store <see cref="JsonDocument"/> natively (only Npgsql maps it
    /// to jsonb), so the test model maps it to text. Everything else follows the production model.
    /// </summary>
    private class InMemoryNotificationsContext : NotificationsDbContext
    {
        public InMemoryNotificationsContext(DbContextOptions<NotificationsDbContext> options)
            : base(options)
        {
        }

        protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
        {
            base.ConfigureConventions(configurationBuilder);

            configurationBuilder.Properties<JsonDocument>()
                .HaveConversion<JsonDocumentToStringConverter>();
        }
    }

    private sealed class JsonDocumentToStringConverter : ValueConverter<JsonDocument, string>
    {
        public JsonDocumentToStringConverter()
            : base(
                document => document.RootElement.GetRawText(),
                json => JsonDocument.Parse(json))
        {
        }
    }

    /// <summary>
    /// Simulates the provider's unique-index violation on <c>IX_EmailMessages_DedupeKey</c>; the
    /// in-memory provider does not enforce unique indexes, so the exception is raised explicitly.
    /// </summary>
    private sealed class DuplicateKeyContext : InMemoryNotificationsContext
    {
        private readonly bool _nestProviderException;

        public DuplicateKeyContext(DbContextOptions<NotificationsDbContext> options, bool nestProviderException = false)
            : base(options)
        {
            _nestProviderException = nestProviderException;
        }

        public override Task<int> SaveChangesAsync(
            bool acceptAllChangesOnSuccess,
            CancellationToken cancellationToken = default)
        {
            PostgresException uniqueViolation = new PostgresException(
                "duplicate key value violates unique constraint \"IX_EmailMessages_DedupeKey\"",
                "ERROR",
                "ERROR",
                "23505");

            Exception inner = _nestProviderException
                ? new InvalidOperationException("batch failed", uniqueViolation)
                : uniqueViolation;

            throw new DbUpdateException("duplicate key", inner);
        }
    }

    [Fact]
    public async Task EnqueueAsync_PersistsPendingRow()
    {
        using NotificationsDbContext context = CreateContext();
        EmailOutbox outbox = new EmailOutbox(context, new FixedTimeProvider(Now));

        await outbox.EnqueueAsync(Request(EmailPurpose.PasswordReset, "dedupe-1"), CancellationToken.None);

        EmailMessage saved = await context.EmailMessages.SingleAsync();
        saved.Purpose.Should().Be(EmailPurpose.PasswordReset);
        saved.Status.Should().Be(EmailMessageStatus.Pending);
        saved.AttemptCount.Should().Be(0);
        saved.NextAttemptAt.Should().Be(Now);
        saved.ToEmail.Should().Be("user@example.com");
        saved.SentAt.Should().BeNull();
    }

    [Fact]
    public async Task EnqueueAsync_DuplicateDedupeKey_IsSwallowed()
    {
        using NotificationsDbContext context = new DuplicateKeyContext(CreateOptions());
        EmailOutbox outbox = new EmailOutbox(context, new FixedTimeProvider(Now));

        Func<Task> enqueue = () => outbox.EnqueueAsync(
            Request(EmailPurpose.EmailConfirmation, "dedupe-duplicate"),
            CancellationToken.None);

        await enqueue.Should().NotThrowAsync();
    }

    [Fact]
    public async Task EnqueueAsync_NestedDuplicateDedupeKey_IsSwallowed()
    {
        using NotificationsDbContext context = new DuplicateKeyContext(CreateOptions(), nestProviderException: true);
        EmailOutbox outbox = new EmailOutbox(context, new FixedTimeProvider(Now));

        Func<Task> enqueue = () => outbox.EnqueueAsync(
            Request(EmailPurpose.EmailConfirmation, "dedupe-nested-duplicate"),
            CancellationToken.None);

        await enqueue.Should().NotThrowAsync(
            "the provider exception may be nested deeper than the immediate InnerException");
    }

    private static EmailRequest Request(EmailPurpose purpose, string dedupeKey)
    {
        return new EmailRequest
        {
            Purpose = purpose,
            ToEmail = "user@example.com",
            ToName = "User",
            Data = new Dictionary<string, string> { ["token"] = "tok" },
            DedupeKey = dedupeKey,
        };
    }

    private static DbContextOptions<NotificationsDbContext> CreateOptions()
    {
        return new DbContextOptionsBuilder<NotificationsDbContext>()
            .UseInMemoryDatabase("notifications-outbox-" + Guid.NewGuid())
            .Options;
    }

    private static NotificationsDbContext CreateContext()
    {
        return new InMemoryNotificationsContext(CreateOptions());
    }
}
