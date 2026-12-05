using Delobytes.App.Backend.Contracts.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Delobytes.App.Backend.Identity.Infrastructure.Persistence;

/// <summary>
/// Builds the Identity context for the EF Core CLI. The host cannot serve as a design-time
/// startup project because it needs Lockbox secrets; this factory only needs the model and an
/// always-empty tenant context. Not registered in DI and free of interceptors.
/// </summary>
public sealed class IdentityDbContextDesignTimeFactory : IDesignTimeDbContextFactory<IdentityDbContext>
{
    private const string FallbackConnectionString =
        "Host=localhost;Database=delobytes;Username=postgres;Password=postgres";

    /// <inheritdoc/>
    public IdentityDbContext CreateDbContext(string[] args)
    {
        string connectionString =
            Environment.GetEnvironmentVariable("ConnectionStrings__Default") ?? FallbackConnectionString;

        DbContextOptions<IdentityDbContext> options = new DbContextOptionsBuilder<IdentityDbContext>()
            .UseNpgsql(connectionString, npgsql =>
                npgsql.MigrationsHistoryTable("__IdentityMigrationsHistory", "identity"))
            .Options;

        return new IdentityDbContext(options, new EmptyTenantContext());
    }

    private sealed class EmptyTenantContext : ITenantContext
    {
        public Guid? TenantId => null;
    }
}
