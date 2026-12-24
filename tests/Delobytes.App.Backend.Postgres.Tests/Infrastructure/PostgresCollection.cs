using Xunit;

namespace Delobytes.App.Backend.Postgres.Tests.Infrastructure;

/// <summary>
/// Shared PostgreSQL server for the integration suite. Groups all tests on one collection so a
/// single container (or one external server connection) serves the whole run.
/// </summary>
[CollectionDefinition(Name)]
public sealed class PostgresCollection : ICollectionFixture<PostgresFixture>
{
    public const string Name = "postgres";
}
