using Delobytes.App.Backend.Finance.Domain.Entities;
using Delobytes.App.Backend.Finance.Domain.Enums;
using Delobytes.App.Backend.Finance.Infrastructure.Persistence;
using Delobytes.App.Backend.Postgres.Tests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace Delobytes.App.Backend.Postgres.Tests;

/// <summary>
/// The journal check constraint requires a line or an order identity for every entry except a
/// penalty, which the channel may charge against the account without naming a unit or an order.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class PnlEntryConstraintTests : PostgresTestBase
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    public PnlEntryConstraintTests(PostgresFixture fixture)
        : base(fixture)
    {
    }

    [Fact]
    public async Task PenaltyWithoutIdentity_IsSaved()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        Guid tenantId = Guid.NewGuid();
        Guid channelId = Guid.NewGuid();
        PnlEntry penalty = NewEntry(channelId, PnlEntryType.Penalty);
        penalty.ExternalLineId = null;
        penalty.ExternalOrderId = null;
        penalty.ExternalProductId = string.Empty;

        await using (FinanceDbContext context = PostgresContextFactory.Finance(ConnectionString, tenantId))
        {
            context.PnlEntries.Add(penalty);
            await context.SaveChangesAsync(cancellationToken);
        }

        await using FinanceDbContext verify = PostgresContextFactory.Finance(ConnectionString, tenantId);
        PnlEntry stored = await verify.PnlEntries.SingleAsync(entry => entry.Id == penalty.Id, cancellationToken);

        stored.Type.Should().Be(PnlEntryType.Penalty);
        stored.ExternalLineId.Should().BeNull();
        stored.ExternalOrderId.Should().BeNull();
    }

    [Fact]
    public async Task NonPenaltyWithoutIdentity_IsRejected()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        Guid tenantId = Guid.NewGuid();
        Guid channelId = Guid.NewGuid();
        PnlEntry sale = NewEntry(channelId, PnlEntryType.Sale);
        sale.ExternalLineId = null;
        sale.ExternalOrderId = null;

        await using FinanceDbContext context = PostgresContextFactory.Finance(ConnectionString, tenantId);
        context.PnlEntries.Add(sale);

        Func<Task> act = () => context.SaveChangesAsync(cancellationToken);
        (await act.Should().ThrowAsync<DbUpdateException>())
            .Which.InnerException.Should().BeOfType<PostgresException>()
            .Which.SqlState.Should().Be(PostgresErrorCodes.CheckViolation);
    }

    private static PnlEntry NewEntry(Guid channelId, PnlEntryType type)
    {
        return new PnlEntry
        {
            Id = Guid.NewGuid(),
            Source = PnlSource.OzonAccrual,
            ReportInstanceKey = "ozon",
            ExternalEntryId = Guid.NewGuid().ToString("N"),
            ChannelId = channelId,
            ExternalLineId = "line-1",
            ExternalProductId = "product-1",
            Kind = PnlEntryKind.Component,
            Type = type,
            Amount = 72m,
            Direction = PnlEntryDirection.Expense,
            Currency = "RUB",
            DocumentDate = new DateOnly(2026, 12, 24),
            PeriodFrom = new DateOnly(2026, 12, 24),
            PeriodTo = new DateOnly(2026, 12, 24),
            ImportedAt = Now,
            CreatedAt = Now,
        };
    }
}
