using Delobytes.App.Backend.Catalog.Application.Interfaces;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Infrastructure.Persistence;
using Delobytes.App.Backend.Postgres.Tests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Delobytes.App.Backend.Postgres.Tests;

/// <summary>
/// Card-level isolation of the product import relies on PostgreSQL savepoints. EF InMemory ignores
/// transactions entirely (the unit suite suppresses <c>TransactionIgnoredWarning</c> and only covers
/// the change-tracker side), so the database behaviour is proven here on a real server.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class ProductImportSavepointTests : PostgresTestBase
{
    private static readonly Guid TenantId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");

    public ProductImportSavepointTests(PostgresFixture fixture)
        : base(fixture)
    {
    }

    [Fact]
    public async Task CardRollback_DiscardsRowsInsertedByFailedCard_WhileEarlierCardCommits()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        await using (CatalogDbContext context = PostgresContextFactory.Catalog(ConnectionString, TenantId))
        {
            ProductImportStore store = new(context);
            using IProductImportBatchTransaction batch = await store.BeginBatchAsync(cancellationToken);

            using (IProductImportCardScope firstCard = await batch.BeginCardAsync(cancellationToken))
            {
                store.AddProduct(NewProduct("P-000001", "SKU-1", "First product"));
                await firstCard.SaveAsync(cancellationToken);
            }

            using (IProductImportCardScope failedCard = await batch.BeginCardAsync(cancellationToken))
            {
                store.AddProduct(NewProduct("P-000002", "SKU-2", "Failed product"));
                await context.SaveChangesAsync(cancellationToken);
                await failedCard.RollbackAsync(cancellationToken);
            }

            await batch.CommitAsync(cancellationToken);
        }

        await using CatalogDbContext verify = PostgresContextFactory.Catalog(ConnectionString, TenantId);
        List<Product> products = await verify.Products.AsNoTracking().ToListAsync(cancellationToken);

        products.Should().ContainSingle();
        products[0].Sku.Should().Be("SKU-1");
    }

    [Fact]
    public async Task CardRollback_RevertsUpdateToAlreadySavedRowInDatabase()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        Guid productId = Guid.NewGuid();

        await using (CatalogDbContext seed = PostgresContextFactory.Catalog(ConnectionString, TenantId))
        {
            Product product = NewProduct("P-000001", "SKU-1", "Seeded product");
            product.Id = productId;
            seed.Products.Add(product);
            await seed.SaveChangesAsync(cancellationToken);
        }

        await using (CatalogDbContext context = PostgresContextFactory.Catalog(ConnectionString, TenantId))
        {
            ProductImportStore store = new(context);
            Product product = await context.Products.SingleAsync(p => p.Id == productId, cancellationToken);

            using IProductImportBatchTransaction batch = await store.BeginBatchAsync(cancellationToken);
            using (IProductImportCardScope card = await batch.BeginCardAsync(cancellationToken))
            {
                product.Name = "Changed by failed card";
                context.ChangeTracker.DetectChanges();
                await context.SaveChangesAsync(cancellationToken);
                await card.RollbackAsync(cancellationToken);
            }

            await batch.CommitAsync(cancellationToken);
        }

        await using CatalogDbContext verify = PostgresContextFactory.Catalog(ConnectionString, TenantId);
        Product stored = await verify.Products.SingleAsync(p => p.Id == productId, cancellationToken);
        stored.Name.Should().Be("Seeded product");
    }

    [Fact]
    public async Task BatchRollback_DiscardsCardsThatWereAlreadySaved()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        await using (CatalogDbContext context = PostgresContextFactory.Catalog(ConnectionString, TenantId))
        {
            ProductImportStore store = new(context);
            using IProductImportBatchTransaction batch = await store.BeginBatchAsync(cancellationToken);

            using (IProductImportCardScope card = await batch.BeginCardAsync(cancellationToken))
            {
                store.AddProduct(NewProduct("P-000003", "SKU-3", "Saved card"));
                await card.SaveAsync(cancellationToken);
            }

            await batch.RollbackAsync(cancellationToken);
        }

        await using CatalogDbContext verify = PostgresContextFactory.Catalog(ConnectionString, TenantId);
        (await verify.Products.CountAsync(cancellationToken)).Should().Be(0);
    }

    private static Product NewProduct(string code, string sku, string name)
    {
        return new Product
        {
            Id = Guid.NewGuid(),
            Code = code,
            Sku = sku,
            Name = name,
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }
}
