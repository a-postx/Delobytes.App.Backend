using System.Text.Json;
using Delobytes.App.Backend.Contracts.Notifications;
using Delobytes.App.Backend.Notifications.Domain;
using Delobytes.App.Backend.Notifications.Infrastructure.Persistence;
using Delobytes.App.Backend.Notifications.Infrastructure.Persistence.Repositories;
using Delobytes.App.Backend.Postgres.Tests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Delobytes.App.Backend.Postgres.Tests;

/// <summary>
/// The claim query relies on <c>FOR UPDATE SKIP LOCKED</c>, which only PostgreSQL really enforces.
/// Two dispatchers running concurrently must claim disjoint rows, and a crashed Sending row must be
/// reclaimable once its timeout passes.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class EmailMessageClaimTests : PostgresTestBase
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan StuckTimeout = TimeSpan.FromMinutes(5);

    public EmailMessageClaimTests(PostgresFixture fixture)
        : base(fixture)
    {
    }

    [Fact]
    public async Task ConcurrentDispatchers_ClaimDisjointRows()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        List<Guid> seeded = await SeedMessagesAsync(10, cancellationToken);

        List<Guid> claimed = new();
        object sync = new();
        TaskCompletionSource<bool> bothClaimed = new(TaskCreationOptions.RunContinuationsAsynchronously);

        async Task DispatchAsync()
        {
            await using NotificationsDbContext context = PostgresContextFactory.Notifications(ConnectionString);
            await using Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction =
                await context.Database.BeginTransactionAsync(CancellationToken.None);

            EmailMessageRepository repository = new(context);
            IReadOnlyList<EmailMessage> batch = await repository.ClaimBatchAsync(
                5,
                Now,
                StuckTimeout,
                CancellationToken.None);

            lock (sync)
            {
                claimed.AddRange(batch.Select(message => message.Id));
            }

            if (Interlocked.Increment(ref claimedCount) == 2)
            {
                bothClaimed.SetResult(true);
            }

            await bothClaimed.Task;
            await transaction.CommitAsync(CancellationToken.None);
        }

        Task first = Task.Run(DispatchAsync);
        Task second = Task.Run(DispatchAsync);

        await Task.WhenAll(first, second);

        claimed.Should().OnlyHaveUniqueItems();
        claimed.Should().BeEquivalentTo(seeded);

        await using NotificationsDbContext verify = PostgresContextFactory.Notifications(ConnectionString);
        List<EmailMessage> stored = await verify.EmailMessages.AsNoTracking().ToListAsync(cancellationToken);
        stored.Should().OnlyContain(message => message.Status == EmailMessageStatus.Sending);
        stored.Should().OnlyContain(message => message.AttemptCount == 1);
    }

    private int claimedCount;

    [Fact]
    public async Task Claim_ReclaimsStuckSendingRow_AndSkipsFuturePending()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        Guid stuck = Guid.NewGuid();
        Guid future = Guid.NewGuid();

        await using (NotificationsDbContext seed = PostgresContextFactory.Notifications(ConnectionString))
        {
            seed.EmailMessages.Add(NewMessage(
                stuck,
                "stuck",
                EmailMessageStatus.Sending,
                updatedAt: Now - TimeSpan.FromMinutes(30),
                nextAttemptAt: Now - TimeSpan.FromMinutes(30)));
            seed.EmailMessages.Add(NewMessage(
                future,
                "future",
                EmailMessageStatus.Pending,
                updatedAt: Now,
                nextAttemptAt: Now.AddHours(1)));
            await seed.SaveChangesAsync(cancellationToken);
        }

        await using NotificationsDbContext context = PostgresContextFactory.Notifications(ConnectionString);
        EmailMessageRepository repository = new(context);

        IReadOnlyList<EmailMessage> claimed = await repository.ClaimBatchAsync(
            10,
            Now,
            StuckTimeout,
            cancellationToken);

        claimed.Should().ContainSingle();
        claimed[0].Id.Should().Be(stuck);
        claimed[0].AttemptCount.Should().Be(2);

        await using NotificationsDbContext verify = PostgresContextFactory.Notifications(ConnectionString);
        EmailMessage pending = await verify.EmailMessages.AsNoTracking().SingleAsync(m => m.Id == future, cancellationToken);
        pending.Status.Should().Be(EmailMessageStatus.Pending);
        pending.AttemptCount.Should().Be(0);
    }

    private async Task<List<Guid>> SeedMessagesAsync(int count, CancellationToken cancellationToken)
    {
        List<Guid> ids = new();

        await using NotificationsDbContext context = PostgresContextFactory.Notifications(ConnectionString);

        for (int index = 0; index < count; index++)
        {
            Guid id = Guid.NewGuid();
            ids.Add(id);
            context.EmailMessages.Add(NewMessage(
                id,
                $"dedupe-{index}",
                EmailMessageStatus.Pending,
                updatedAt: Now,
                nextAttemptAt: Now.AddSeconds(-index)));
        }

        await context.SaveChangesAsync(cancellationToken);

        return ids;
    }

    private static EmailMessage NewMessage(
        Guid id,
        string dedupeKey,
        EmailMessageStatus status,
        DateTimeOffset updatedAt,
        DateTimeOffset nextAttemptAt)
    {
        return new EmailMessage
        {
            Id = id,
            DedupeKey = dedupeKey,
            Purpose = EmailPurpose.EmailConfirmation,
            ToEmail = "user@example.test",
            TemplateData = JsonDocument.Parse("{}"),
            Status = status,
            AttemptCount = status == EmailMessageStatus.Sending ? 1 : 0,
            NextAttemptAt = nextAttemptAt,
            CreatedAt = updatedAt,
            UpdatedAt = updatedAt,
        };
    }
}
