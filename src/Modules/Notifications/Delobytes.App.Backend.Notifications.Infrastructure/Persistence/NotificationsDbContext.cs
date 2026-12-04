using Delobytes.App.Backend.Notifications.Domain;
using Delobytes.App.Backend.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Delobytes.App.Backend.Notifications.Infrastructure.Persistence;

/// <summary>
/// EF Core DbContext for the Notifications module. Deliberately not tenant-scoped: the outbox spans
/// users of all tenants, and an email is enqueued from anonymous flows (registration, password
/// reset) where no tenant context exists at all.
/// </summary>
public class NotificationsDbContext : DbContext
{
    /// <summary>
    /// Initializes a new instance of the <see cref="NotificationsDbContext"/> class.
    /// </summary>
    /// <param name="options">DbContext options.</param>
    public NotificationsDbContext(DbContextOptions<NotificationsDbContext> options)
        : base(options)
    {
    }

    /// <summary>
    /// Gets or sets the email outbox entity set.
    /// </summary>
    public DbSet<EmailMessage> EmailMessages => Set<EmailMessage>();

    /// <inheritdoc/>
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Same converters and key conventions as the tenant-scoped module contexts; only the
        // tenant filter and the tenant stamping are skipped.
        configurationBuilder.AddSharedModelConventions();
    }

    /// <inheritdoc/>
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.HasDefaultSchema("notifications");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(NotificationsDbContext).Assembly);
    }
}
