using System;
using Delobytes.App.Backend.Notifications.Infrastructure.Persistence;
using Delobytes.App.Backend.Notifications.Infrastructure.Persistence.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Delobytes.App.Backend.Tests.Notifications;

/// <summary>
/// Guards the claim query: the dispatcher must lock claimed rows so two instances never send the
/// same message, and it must reclaim a <c>Sending</c> row abandoned by a crashed pass. There is no
/// PostgreSQL instance in the unit suite, so the shape of the generated SQL is asserted the same way
/// the Finance store tests do it.
/// </summary>
public class EmailMessageRepositoryTests
{
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void BuildClaimQuery_LocksClaimedRowsAndSkipsRowsLockedByAnotherDispatcher()
    {
        using NotificationsDbContext context = CreateContext();
        EmailMessageRepository repository = new EmailMessageRepository(context);

        string sql = repository
            .BuildClaimQuery(Now, TimeSpan.FromMinutes(5), 20)
            .ToQueryString();

        sql.Should().Contain("FOR UPDATE SKIP LOCKED");
        sql.Should().Contain("LIMIT");
    }

    [Fact]
    public void BuildClaimQuery_TakesDuePendingRowsAndReclaimsStuckSendingRows()
    {
        using NotificationsDbContext context = CreateContext();
        EmailMessageRepository repository = new EmailMessageRepository(context);

        string sql = repository
            .BuildClaimQuery(Now, TimeSpan.FromMinutes(5), 20)
            .ToQueryString();

        sql.Should().Contain("'Pending'");
        sql.Should().Contain("\"NextAttemptAt\"");
        sql.Should().Contain("'Sending'");
        sql.Should().Contain("\"UpdatedAt\"");
        sql.Should().Contain("FROM notifications.\"EmailMessages\"");
    }

    private static NotificationsDbContext CreateContext()
    {
        // ToQueryString needs a relational provider; no connection is opened.
        DbContextOptions<NotificationsDbContext> options = new DbContextOptionsBuilder<NotificationsDbContext>()
            .UseNpgsql("Host=localhost;Database=delobytes_tests;Username=postgres;Password=postgres")
            .Options;

        return new NotificationsDbContext(options);
    }
}
