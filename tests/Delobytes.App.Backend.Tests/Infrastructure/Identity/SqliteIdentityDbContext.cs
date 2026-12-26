using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Delobytes.App.Backend.Tests.Infrastructure.Identity;

/// <summary>
/// Identity context over SQLite. SQLite cannot compare DateTimeOffset in SQL, so the columns are
/// stored as UTC ticks to let date predicates execute server-side the way Npgsql does with
/// timestamptz.
/// </summary>
internal sealed class SqliteIdentityDbContext : IdentityDbContext
{
    public SqliteIdentityDbContext(DbContextOptions<IdentityDbContext> options, ITenantContext tenantContext)
        : base(options, tenantContext)
    {
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        foreach (IMutableEntityType entityType in modelBuilder.Model.GetEntityTypes())
        {
            foreach (IMutableProperty property in entityType.GetProperties())
            {
                if (property.ClrType == typeof(DateTimeOffset))
                {
                    property.SetValueConverter(new ValueConverter<DateTimeOffset, long>(
                        value => value.ToUnixTimeMilliseconds(),
                        value => DateTimeOffset.FromUnixTimeMilliseconds(value)));
                }
                else if (property.ClrType == typeof(DateTimeOffset?))
                {
                    property.SetValueConverter(new ValueConverter<DateTimeOffset?, long?>(
                        value => value.HasValue ? value.Value.ToUnixTimeMilliseconds() : null,
                        value => value.HasValue ? DateTimeOffset.FromUnixTimeMilliseconds(value.Value) : null));
                }
            }
        }
    }
}
