using Delobytes.App.Backend.Catalog.Infrastructure.Persistence;
using Delobytes.App.Backend.Finance.Infrastructure.Persistence;
using Delobytes.App.Backend.Integrations.Infrastructure.Persistence;
using Delobytes.App.Backend.Notifications.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Delobytes.App.Backend.Postgres.Tests.Infrastructure;

/// <summary>
/// Builds module DbContexts against the real PostgreSQL connection string. Migrations are applied
/// once by the test base; the contexts only open connections when a query or transaction runs.
/// </summary>
public static class PostgresContextFactory
{
    public static CatalogDbContext Catalog(string connectionString, Guid? tenantId)
    {
        return new CatalogDbContext(BuildOptions<CatalogDbContext>(connectionString), new TestTenantContext(tenantId));
    }

    public static IntegrationsDbContext Integrations(string connectionString, Guid? tenantId)
    {
        return new IntegrationsDbContext(BuildOptions<IntegrationsDbContext>(connectionString), new TestTenantContext(tenantId));
    }

    public static FinanceDbContext Finance(string connectionString, Guid? tenantId)
    {
        return new FinanceDbContext(BuildOptions<FinanceDbContext>(connectionString), new TestTenantContext(tenantId));
    }

    public static NotificationsDbContext Notifications(string connectionString)
    {
        return new NotificationsDbContext(BuildOptions<NotificationsDbContext>(connectionString));
    }

    private static DbContextOptions<TContext> BuildOptions<TContext>(string connectionString)
        where TContext : DbContext
    {
        return new DbContextOptionsBuilder<TContext>()
            .UseNpgsql(connectionString)
            .Options;
    }
}
