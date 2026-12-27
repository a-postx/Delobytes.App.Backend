using Delobytes.App.Backend.Postgres.Tests.Infrastructure;
using FluentAssertions;
using Npgsql;
using Xunit;

namespace Delobytes.App.Backend.Postgres.Tests;

/// <summary>
/// Smoke test for the PostgreSQL test infrastructure: every module's migrations and data backfills
/// must apply to an empty real database and the second run must be a no-op. The unit suite can
/// execute none of this, because EF InMemory and SQLite do not speak the SQL the migrations emit.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class MigrationSmokeTests
{
    private static readonly string[] ExpectedSchemas =
    {
        "billing",
        "catalog",
        "finance",
        "identity",
        "integrations",
        "notifications",
        "sales",
    };

    private readonly PostgresFixture _fixture;

    public MigrationSmokeTests(PostgresFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task MigrateAsync_OnEmptyDatabase_AppliesEveryModuleAndIsRepeatable()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        PostgresTestDatabase database = await _fixture.CreateDatabaseAsync(cancellationToken);

        await PostgresHost.MigrateAsync(database.ConnectionString, cancellationToken);
        await PostgresHost.MigrateAsync(database.ConnectionString, cancellationToken);

        await using NpgsqlConnection connection = new(database.ConnectionString);
        await connection.OpenAsync(cancellationToken);

        IReadOnlyList<string> historyTables = await ReadHistoryTablesAsync(connection, cancellationToken);

        historyTables.Should().BeEquivalentTo(
            ExpectedSchemas.Select(schema => $"{schema}.__{ToTitleCase(schema)}MigrationsHistory"));
    }

    private static async Task<IReadOnlyList<string>> ReadHistoryTablesAsync(
        NpgsqlConnection connection,
        CancellationToken cancellationToken)
    {
        await using NpgsqlCommand command = connection.CreateCommand();
        command.CommandText = """
            SELECT table_schema || '.' || table_name
            FROM information_schema.tables
            WHERE table_name LIKE '__%MigrationsHistory'
            ORDER BY table_schema
            """;

        List<string> tables = new();
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            tables.Add(reader.GetString(0));
        }

        return tables;
    }

    private static string ToTitleCase(string value)
    {
        return char.ToUpperInvariant(value[0]) + value[1..];
    }
}
