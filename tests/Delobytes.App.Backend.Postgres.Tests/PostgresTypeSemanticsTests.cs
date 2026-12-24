using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Infrastructure.Persistence;
using Delobytes.App.Backend.Catalog.Infrastructure.Persistence.Repositories;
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
/// PostgreSQL-specific type and collation behaviour that differs from InMemory and SQLite:
/// timestamptz normalisation, numeric scale rounding, text[] defaults and case-insensitive search.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class PostgresTypeSemanticsTests : PostgresTestBase
{
    public PostgresTypeSemanticsTests(PostgresFixture fixture)
        : base(fixture)
    {
    }

    [Fact]
    public async Task PnlLineColumn_IsTimestamptzWithTextArrayDefault()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        await using NpgsqlConnection connection = new(ConnectionString);
        await connection.OpenAsync(cancellationToken);

        await using NpgsqlCommand command = connection.CreateCommand();
        command.CommandText = """
            SELECT column_name, data_type, column_default
            FROM information_schema.columns
            WHERE table_schema = 'finance' AND table_name = 'PnlLines'
              AND column_name IN ('CreatedAt', 'MissingDocumentTypes')
            """;

        Dictionary<string, (string DataType, string? Default)> columns = new();
        await using (NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                columns[reader.GetString(0)] = (reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2));
            }
        }

        columns["CreatedAt"].DataType.Should().Be("timestamp with time zone");
        columns["MissingDocumentTypes"].DataType.Should().Be("ARRAY");
        columns["MissingDocumentTypes"].Default.Should().Contain("ARRAY[]::text[]");
    }

    [Fact]
    public async Task PnlLine_RoundTripsTimestamptzNumericAndTextArray()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        Guid tenantId = Guid.NewGuid();
        Guid lineId = Guid.NewGuid();
        DateTimeOffset createdAt = new(2026, 12, 24, 17, 30, 0, TimeSpan.FromHours(5));

        await using (FinanceDbContext context = PostgresContextFactory.Finance(ConnectionString, tenantId))
        {
            context.PnlLines.Add(new PnlLine
            {
                Id = lineId,
                OrderLineId = Guid.NewGuid(),
                RevenueAmount = 204.126m,
                Currency = "RUB",
                MissingDocumentTypes = new List<string> { "Logistics", "Commission" },
                CreatedAt = createdAt,
            });
            await context.SaveChangesAsync(cancellationToken);
        }

        await using FinanceDbContext verify = PostgresContextFactory.Finance(ConnectionString, tenantId);
        PnlLine stored = await verify.PnlLines.AsNoTracking().SingleAsync(line => line.Id == lineId, cancellationToken);

        stored.RevenueAmount.Should().Be(204.13m);
        stored.MissingDocumentTypes.Should().Equal("Logistics", "Commission");
        stored.CreatedAt.ToUniversalTime().Should().Be(createdAt.ToUniversalTime());
    }

    [Fact]
    public async Task SupplierSearch_IsCaseInsensitiveInPostgres()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        Guid tenantId = Guid.NewGuid();

        await using (CatalogDbContext seed = PostgresContextFactory.Catalog(ConnectionString, tenantId))
        {
            seed.Suppliers.Add(new Supplier
            {
                Id = Guid.NewGuid(),
                Inn = "1234567890",
                Name = "Alpha Trading",
                IsActive = true,
                CreatedAt = DateTimeOffset.UtcNow,
            });
            seed.Suppliers.Add(new Supplier
            {
                Id = Guid.NewGuid(),
                Inn = "1234567891",
                Name = "Beta Corp",
                IsActive = true,
                CreatedAt = DateTimeOffset.UtcNow,
            });
            await seed.SaveChangesAsync(cancellationToken);
        }

        await using CatalogDbContext context = PostgresContextFactory.Catalog(ConnectionString, tenantId);
        SupplierRepository repository = new(context);

        (int total, IReadOnlyList<Supplier> items) = await repository.GetPagedAsync(
            isActive: null,
            search: "ALPHA",
            skip: 0,
            take: 10,
            sortBy: "name",
            descending: false,
            cancellationToken);

        total.Should().Be(1);
        items.Should().ContainSingle().Which.Name.Should().Be("Alpha Trading");
    }
}
