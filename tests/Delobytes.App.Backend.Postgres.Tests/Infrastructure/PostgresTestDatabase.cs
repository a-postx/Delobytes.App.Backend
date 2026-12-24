namespace Delobytes.App.Backend.Postgres.Tests.Infrastructure;

/// <summary>
/// A freshly created PostgreSQL database owned by <see cref="PostgresFixture"/>. The fixture drops
/// it when the collection finishes; tests only carry this handle to build connections and hosts.
/// </summary>
public sealed class PostgresTestDatabase
{
    public PostgresTestDatabase(string name, string connectionString)
    {
        Name = name;
        ConnectionString = connectionString;
    }

    public string Name { get; }

    public string ConnectionString { get; }
}
