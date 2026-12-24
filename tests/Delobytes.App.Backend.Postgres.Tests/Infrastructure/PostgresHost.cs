using Delobytes.App.Backend.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;

namespace Delobytes.App.Backend.Postgres.Tests.Infrastructure;

/// <summary>
/// Builds the real application host against a PostgreSQL database and applies module migrations.
/// This goes through <see cref="Program.CreateApp"/> and <see cref="Delobytes.App.Backend.Infrastructure.MigrationExtensions"/>
/// on purpose: a hand-written options builder would miss exactly the production wiring the tests
/// are meant to protect (connection strings, schemas, migration history tables, seed data).
/// </summary>
public static class PostgresHost
{
    private const string JwtSecretKey = "tests-only-signing-key-0123456789abcdef";

    /// <summary>
    /// Applies pending migrations and data backfills for every discovered module.
    /// </summary>
    public static async Task MigrateAsync(string connectionString, CancellationToken cancellationToken = default)
    {
        WebApplication? app = null;

        try
        {
            app = await Program.CreateApp(
                Array.Empty<string>(),
                builder =>
                {
                    builder.Configuration.AddInMemoryCollection(CreateSettings(connectionString));
                });

            await app.Services.MigrateAsync(cancellationToken);
        }
        finally
        {
            if (app is not null)
            {
                await app.DisposeAsync();
            }
        }
    }

    private static Dictionary<string, string?> CreateSettings(string connectionString)
    {
        return new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["YC:Enabled"] = "false",
            ["Database:MigrateOnStartup"] = "false",
            ["Background:Enabled"] = "false",
            ["Messaging:UseInMemory"] = "true",
            ["Observability:UseRemoteSink"] = "false",
            ["Notifications:Enabled"] = "false",
            ["AppSecrets:ConnectionString"] = connectionString,
            ["AppSecrets:JwtSecretKey"] = JwtSecretKey,
        };
    }
}
