using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace Delobytes.App.Backend.Postgres.Tests.Infrastructure;

/// <summary>
/// Owns the PostgreSQL server the integration suite runs against. A local run starts a disposable
/// container via Docker; CI and servers with an already running PostgreSQL point
/// <c>DELOBYTES_TEST_PG_CONNECTION</c> at it instead, which skips Testcontainers entirely.
/// The role in that connection string must be allowed to create databases.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    public const string ExternalConnectionStringVariable = "DELOBYTES_TEST_PG_CONNECTION";
    public const string ImageVariable = "DELOBYTES_TEST_PG_IMAGE";

    private const string DefaultImage = "postgres:17-alpine";
    private const string AdminDatabase = "postgres";

    private readonly List<string> _createdDatabases = new();
    private PostgreSqlContainer? _container;
    private NpgsqlConnectionStringBuilder _adminConnection = null!;

    public async ValueTask InitializeAsync()
    {
        string? external = Environment.GetEnvironmentVariable(ExternalConnectionStringVariable);

        if (!string.IsNullOrWhiteSpace(external))
        {
            _adminConnection = new NpgsqlConnectionStringBuilder(external) { Database = AdminDatabase };
            return;
        }

        string image = Environment.GetEnvironmentVariable(ImageVariable) ?? DefaultImage;

        _container = new PostgreSqlBuilder(image)
            .WithUsername("postgres")
            .WithPassword("postgres")
            .WithDatabase(AdminDatabase)
            .Build();

        await _container.StartAsync();

        _adminConnection = new NpgsqlConnectionStringBuilder(_container.GetConnectionString())
        {
            Database = AdminDatabase,
        };
    }

    /// <summary>
    /// Creates an empty database on the fixture's server. Every call returns a database no other
    /// test sees, so test classes can run in parallel without sharing schemas or seed data.
    /// </summary>
    public async Task<PostgresTestDatabase> CreateDatabaseAsync(CancellationToken cancellationToken = default)
    {
        string name = "delobytes_test_" + Guid.NewGuid().ToString("N");

        await using (NpgsqlConnection connection = new(_adminConnection.ConnectionString))
        {
            await connection.OpenAsync(cancellationToken);
            await using NpgsqlCommand command = connection.CreateCommand();
            command.CommandText = $"CREATE DATABASE \"{name}\"";
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        _createdDatabases.Add(name);

        NpgsqlConnectionStringBuilder databaseConnection = new(_adminConnection.ConnectionString)
        {
            Database = name,
        };

        return new PostgresTestDatabase(name, databaseConnection.ConnectionString);
    }

    public async ValueTask DisposeAsync()
    {
        if (_container is not null)
        {
            await _container.DisposeAsync();
            return;
        }

        await using NpgsqlConnection connection = new(_adminConnection.ConnectionString);
        await connection.OpenAsync();

        foreach (string name in _createdDatabases)
        {
            await using NpgsqlCommand command = connection.CreateCommand();
            command.CommandText = $"DROP DATABASE IF EXISTS \"{name}\" WITH (FORCE)";
            await command.ExecuteNonQueryAsync();
        }
    }
}
