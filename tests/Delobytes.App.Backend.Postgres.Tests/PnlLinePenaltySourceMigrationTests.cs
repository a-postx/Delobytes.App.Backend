using Delobytes.App.Backend.Contracts.Accounting;
using Delobytes.App.Backend.Finance.Domain.Entities;
using Delobytes.App.Backend.Finance.Domain.Enums;
using Delobytes.App.Backend.Finance.Infrastructure.Persistence;
using Delobytes.App.Backend.Postgres.Tests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace Delobytes.App.Backend.Postgres.Tests;

/// <summary>
/// The PenaltySource column was first added with an empty default. The corrective migration must
/// repair such rows, otherwise EF cannot materialise a PnlLine entity because '' is not a
/// ValueSource name.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class PnlLinePenaltySourceMigrationTests
{
    private const string PreviousMigration = "20261231043443_AddPnlLinePenaltyAmount";
    private static readonly DateTimeOffset Now = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);

    private readonly PostgresFixture _fixture;

    public PnlLinePenaltySourceMigrationTests(PostgresFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task Migrate_RepairsEmptyPenaltySourceOfExistingLine()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        PostgresTestDatabase database = await _fixture.CreateDatabaseAsync(cancellationToken);
        Guid tenantId = Guid.NewGuid();
        Guid lineId = Guid.NewGuid();

        await using (FinanceDbContext context = PostgresContextFactory.Finance(database.ConnectionString, tenantId))
        {
            await context.GetService<IMigrator>().MigrateAsync(PreviousMigration, cancellationToken);

            context.PnlLines.Add(NewLine(lineId));
            await context.SaveChangesAsync(cancellationToken);

            // Reproduce a row written by the old migration's empty default.
            await context.Database.ExecuteSqlRawAsync(
                "UPDATE finance.\"PnlLines\" SET \"PenaltySource\" = '' WHERE \"Id\" = {0}",
                new object[] { lineId },
                cancellationToken);

            await context.GetService<IMigrator>().MigrateAsync(null, cancellationToken);
        }

        await using FinanceDbContext verify = PostgresContextFactory.Finance(database.ConnectionString, tenantId);
        PnlLine stored = await verify.PnlLines
            .AsNoTracking()
            .SingleAsync(line => line.Id == lineId, cancellationToken);

        stored.PenaltySource.Should().Be(ValueSource.Unknown);
    }

    private static PnlLine NewLine(Guid lineId)
    {
        return new PnlLine
        {
            Id = lineId,
            OrderLineId = Guid.NewGuid(),
            Currency = "RUB",
            EntryCount = 1,
            State = PnlLineState.Calculated,
            CompletenessState = PnlLineCompleteness.Complete,
            MissingDocumentTypes = new List<string>(),
            CreatedAt = Now,
        };
    }
}
