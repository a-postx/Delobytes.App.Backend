using System;
using Microsoft.EntityFrameworkCore;

namespace Delobytes.App.Backend.TestModule.Api;

/// <summary>
/// DbContext of the test-only module, migrated on SQLite in the composition integration test.
/// </summary>
public sealed class TestModuleDbContext : DbContext
{
    public TestModuleDbContext(DbContextOptions<TestModuleDbContext> options)
        : base(options)
    {
    }

    public DbSet<TestModuleItem> Items => Set<TestModuleItem>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TestModuleItem>(entity =>
        {
            entity.ToTable("TestModuleItems");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Id).ValueGeneratedNever();
            entity.Property(item => item.Name).HasMaxLength(200).IsRequired();
        });
    }
}

/// <summary>
/// Entity stored by the test module.
/// </summary>
public sealed class TestModuleItem
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;
}
