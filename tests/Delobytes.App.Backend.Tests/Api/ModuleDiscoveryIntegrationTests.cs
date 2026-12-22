using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Delobytes.App.Backend.Contracts.Modules;
using Delobytes.App.Backend.Infrastructure;
using Delobytes.App.Backend.TestModule.Api;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Delobytes.App.Backend.Tests.Api;

/// <summary>
/// Verifies module discovery through <c>Modules:Additional</c> and migration application from the
/// module-owned DbContext registry.
/// </summary>
public sealed class ModuleDiscoveryIntegrationTests
{
    private static readonly string[] ConventionModuleAssemblies =
    {
        "Delobytes.App.Backend.Catalog.Api",
        "Delobytes.App.Backend.Finance.Api",
        "Delobytes.App.Backend.Identity.Api",
        "Delobytes.App.Backend.Integrations.Api",
        "Delobytes.App.Backend.Notifications.Api",
        "Delobytes.App.Backend.Sales.Api",
    };

    [Fact]
    public async Task AdditionalModuleAssembly_IsDiscoveredAndItsMigrationsAreApplied()
    {
        string databasePath = Path.Combine(Path.GetTempPath(), $"module-migration-{Guid.NewGuid():N}.db");
        Dictionary<string, string?> settings = new()
        {
            ["YC:Enabled"] = "false",
            ["Database:MigrateOnStartup"] = "false",
            ["Background:Enabled"] = "false",
            ["Messaging:UseInMemory"] = "true",
            ["Observability:UseRemoteSink"] = "false",
            ["Notifications:Enabled"] = "false",
            ["AppSecrets:ConnectionString"] = "Host=localhost;Database=delobytes_tests;Username=tests;Password=tests",
            ["AppSecrets:JwtSecretKey"] = "tests-only-signing-key-0123456789abcdef",
            ["Modules:Additional:0"] = "Delobytes.App.Backend.Tests",
            ["TestModule:ConnectionString"] = $"Data Source={databasePath};Pooling=False",
        };

        for (int index = 0; index < ConventionModuleAssemblies.Length; index++)
        {
            settings[$"Modules:Disabled:{index}"] = ConventionModuleAssemblies[index];
        }

        WebApplication? app = null;
        try
        {
            app = await Program.CreateApp(
                Array.Empty<string>(),
                builder =>
                {
                    builder.WebHost.UseTestServer();
                    builder.Configuration.AddInMemoryCollection(settings);
                });

            IReadOnlyList<IModule> modules = app.Services.GetRequiredService<IReadOnlyList<IModule>>();
            modules.Select(module => module.ModuleId).Should().Equal("TestModule");

            await app.Services.MigrateAsync();

            IModuleDbContextRegistry registry = app.Services.GetRequiredService<IModuleDbContextRegistry>();
            registry.All.Should().ContainSingle()
                .Which.Should().Be(new ModuleDbContextDescriptor(typeof(TestModuleDbContext), "TestModule"));

            await using SqliteConnection connection = new($"Data Source={databasePath};Pooling=False");
            await connection.OpenAsync();
            await using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'TestModuleItems'";
            object? result = await command.ExecuteScalarAsync();

            Convert.ToInt32(result, CultureInfo.InvariantCulture).Should().Be(1);
        }
        finally
        {
            if (app is not null)
            {
                await app.DisposeAsync();
            }

            if (File.Exists(databasePath))
            {
                File.Delete(databasePath);
            }
        }
    }
}
