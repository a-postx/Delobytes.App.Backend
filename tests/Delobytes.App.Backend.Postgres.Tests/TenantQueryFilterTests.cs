using System.Security;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Infrastructure.Persistence;
using Delobytes.App.Backend.Postgres.Tests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Delobytes.App.Backend.Postgres.Tests;

/// <summary>
/// Tenant isolation is enforced by an EF query filter and by SaveChanges guards. These tests prove
/// it on PostgreSQL, including reading and writing across two real connections and the case of a
/// missing tenant, which the InMemory tests model only on one context at a time.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class TenantQueryFilterTests : PostgresTestBase
{
    public TenantQueryFilterTests(PostgresFixture fixture)
        : base(fixture)
    {
    }

    [Fact]
    public async Task QueryFilter_ReturnsOnlyCurrentTenantRows()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        Guid tenantA = Guid.NewGuid();
        Guid tenantB = Guid.NewGuid();

        await SeedSupplierAsync(tenantA, "Supplier A", "1111111111", cancellationToken);
        await SeedSupplierAsync(tenantB, "Supplier B", "2222222222", cancellationToken);

        await using (CatalogDbContext contextA = PostgresContextFactory.Catalog(ConnectionString, tenantA))
        {
            List<Supplier> suppliers = await contextA.Suppliers.AsNoTracking().ToListAsync(cancellationToken);
            suppliers.Should().ContainSingle();
            suppliers[0].Name.Should().Be("Supplier A");
        }

        await using (CatalogDbContext contextB = PostgresContextFactory.Catalog(ConnectionString, tenantB))
        {
            List<Supplier> suppliers = await contextB.Suppliers.AsNoTracking().ToListAsync(cancellationToken);
            suppliers.Should().ContainSingle();
            suppliers[0].Name.Should().Be("Supplier B");
        }

        await using (CatalogDbContext noTenant = PostgresContextFactory.Catalog(ConnectionString, null))
        {
            (await noTenant.Suppliers.CountAsync(cancellationToken)).Should().Be(0);
        }
    }

    [Fact]
    public async Task SaveChanges_WithoutTenant_ThrowsSecurityException()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        await using CatalogDbContext context = PostgresContextFactory.Catalog(ConnectionString, null);
        context.Suppliers.Add(NewSupplier("Orphan supplier", "3333333333"));

        Func<Task> act = () => context.SaveChangesAsync(cancellationToken);

        await act.Should().ThrowAsync<SecurityException>()
            .WithMessage("*without a resolved TenantId*");
    }

    [Fact]
    public async Task CrossTenantWrite_IsRejected()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        Guid tenantA = Guid.NewGuid();
        Guid tenantB = Guid.NewGuid();

        Guid supplierId = await SeedSupplierAsync(tenantA, "Supplier A", "4444444444", cancellationToken);

        await using CatalogDbContext contextB = PostgresContextFactory.Catalog(ConnectionString, tenantB);
        Supplier foreign = await contextB.Suppliers
            .IgnoreQueryFilters()
            .SingleAsync(s => s.Id == supplierId, cancellationToken);

        foreign.Name = "Hijacked";

        Func<Task> act = () => contextB.SaveChangesAsync(cancellationToken);

        await act.Should().ThrowAsync<SecurityException>()
            .WithMessage("*Cross-tenant write*");
    }

    private async Task<Guid> SeedSupplierAsync(
        Guid tenantId,
        string name,
        string inn,
        CancellationToken cancellationToken)
    {
        Supplier supplier = NewSupplier(name, inn);

        await using CatalogDbContext context = PostgresContextFactory.Catalog(ConnectionString, tenantId);
        context.Suppliers.Add(supplier);
        await context.SaveChangesAsync(cancellationToken);

        return supplier.Id;
    }

    private static Supplier NewSupplier(string name, string inn)
    {
        return new Supplier
        {
            Id = Guid.NewGuid(),
            Inn = inn,
            Name = name,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }
}
