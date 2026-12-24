using Delobytes.App.Backend.Catalog.Infrastructure.Persistence;
using Delobytes.App.Backend.Finance.Infrastructure.Persistence;
using Delobytes.App.Backend.Integrations.Infrastructure.Persistence;
using Delobytes.App.Backend.Notifications.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Delobytes.App.Backend.Postgres.Tests.Infrastructure;

/// <summary>
/// Base for integration test classes: every class gets its own migrated PostgreSQL database, so
/// classes can run in parallel without sharing schemas, seed rows or locks.
/// </summary>
public abstract class PostgresTestBase : IAsyncLifetime
{
    protected PostgresTestBase(PostgresFixture fixture)
    {
        Fixture = fixture;
    }

    protected PostgresFixture Fixture { get; }

    protected PostgresTestDatabase Database { get; private set; } = null!;

    protected string ConnectionString => Database.ConnectionString;

    public async ValueTask InitializeAsync()
    {
        Database = await Fixture.CreateDatabaseAsync();
        await PostgresHost.MigrateAsync(ConnectionString);
    }

    public ValueTask DisposeAsync()
    {
        return ValueTask.CompletedTask;
    }
}
