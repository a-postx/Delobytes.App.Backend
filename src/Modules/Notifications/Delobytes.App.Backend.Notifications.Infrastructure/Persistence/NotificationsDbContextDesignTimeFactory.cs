using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Delobytes.App.Backend.Notifications.Infrastructure.Persistence;

/// <summary>
/// Builds the Notifications context for the EF Core CLI. The host cannot serve as a design-time
/// startup project because <c>AddNotificationsInfrastructure</c> throws when the mailer key is
/// missing; this factory only needs the model. Not registered in DI and free of interceptors.
/// </summary>
public sealed class NotificationsDbContextDesignTimeFactory : IDesignTimeDbContextFactory<NotificationsDbContext>
{
    private const string FallbackConnectionString =
        "Host=localhost;Database=delobytes;Username=postgres;Password=postgres";

    /// <inheritdoc/>
    public NotificationsDbContext CreateDbContext(string[] args)
    {
        string connectionString =
            Environment.GetEnvironmentVariable("ConnectionStrings__Default") ?? FallbackConnectionString;

        DbContextOptions<NotificationsDbContext> options = new DbContextOptionsBuilder<NotificationsDbContext>()
            .UseNpgsql(connectionString, npgsql =>
                npgsql.MigrationsHistoryTable("__NotificationsMigrationsHistory", "notifications"))
            .Options;

        return new NotificationsDbContext(options);
    }
}
