using Delobytes.App.Backend.Contracts.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Delobytes.App.Backend.Sales.Infrastructure.Persistence;

/// <summary>
/// Builds the Sales context for the EF Core CLI. The host cannot serve as a design-time
/// startup project because <c>AddSalesInfrastructure</c> requires a configured connection
/// string; this factory only needs the model. Not registered in DI and free of interceptors:
/// there is no design-time user or tenant, and neither affects the model.
/// </summary>
public sealed class SalesDbContextDesignTimeFactory : IDesignTimeDbContextFactory<SalesDbContext>
{
    private const string FallbackConnectionString =
        "Host=localhost;Database=delobytes;Username=postgres;Password=postgres";

    /// <inheritdoc/>
    public SalesDbContext CreateDbContext(string[] args)
    {
        string connectionString =
            Environment.GetEnvironmentVariable("ConnectionStrings__Default") ?? FallbackConnectionString;

        DbContextOptions<SalesDbContext> options = new DbContextOptionsBuilder<SalesDbContext>()
            .UseNpgsql(connectionString, npgsql =>
                npgsql.MigrationsHistoryTable("__SalesMigrationsHistory", "sales"))
            .Options;

        return new SalesDbContext(options, new DesignTimeTenantContext());
    }

    private sealed class DesignTimeTenantContext : ITenantContext
    {
        public Guid? TenantId => null;
    }
}
