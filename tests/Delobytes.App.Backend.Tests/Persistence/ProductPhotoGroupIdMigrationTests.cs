using System;
using System.Collections.Generic;
using System.Linq;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Infrastructure.Migrations;
using Delobytes.App.Backend.Catalog.Infrastructure.Persistence;
using Delobytes.App.Backend.Contracts.Interfaces;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Tests.Persistence;

/// <summary>
/// Guards the GroupId migration and the EF model around it. The InMemory provider cannot execute
/// the migration, so the operations are inspected verbatim, the same way the photo-split backfill
/// is guarded.
/// </summary>
public class ProductPhotoGroupIdMigrationTests
{
    private const string GroupIndex = "IX_ProductPhotos_TenantId_ProductId_GroupId_SizeVariant";

    [Fact]
    public void Migration_BackfillsExistingRowsBeforeCreatingTheUniqueIndex()
    {
        List<MigrationOperation> operations = CollectUpOperations();

        int addColumn = IndexOf<AddColumnOperation>(operations, o => o.Name == "GroupId");
        List<int> backfills = IndicesOf<SqlOperation>(
            operations,
            o => o.Sql.Contains("UPDATE catalog.\"ProductPhotos\"", StringComparison.Ordinal));
        int dropDefault = IndexOf<SqlOperation>(
            operations,
            o => o.Sql.Contains("DROP DEFAULT", StringComparison.Ordinal));
        int createIndex = IndexOf<CreateIndexOperation>(operations, o => o.Name == GroupIndex);

        addColumn.Should().BeGreaterThanOrEqualTo(0);
        backfills.Should().ContainSingle();
        dropDefault.Should().BeGreaterThanOrEqualTo(0);
        createIndex.Should().BeGreaterThanOrEqualTo(0);

        addColumn.Should().BeLessThan(backfills[0], "the column must exist before it can be filled");
        backfills[0].Should().BeLessThan(createIndex, "group ids must exist before uniqueness is enforced");
        backfills[0].Should().BeLessThan(dropDefault, "the temporary default stays until the backfill completes");
    }

    [Fact]
    public void Migration_GroupsOldRowsByProductAndDisplayOrder()
    {
        SqlOperation backfill = CollectUpOperations()
            .OfType<SqlOperation>()
            .Single(o => o.Sql.Contains("UPDATE catalog.\"ProductPhotos\"", StringComparison.Ordinal));

        backfill.Sql.Should().Contain("gen_random_uuid()");
        backfill.Sql.Should().Contain("GROUP BY \"TenantId\", \"ProductId\", \"DisplayOrder\"");
        backfill.Sql.Should().Contain("p.\"TenantId\" = g.\"TenantId\"");
        backfill.Sql.Should().Contain("p.\"ProductId\" = g.\"ProductId\"");
        backfill.Sql.Should().Contain("p.\"DisplayOrder\" = g.\"DisplayOrder\"");
    }

    [Fact]
    public void Model_HasUniqueGroupVariantIndexAmongLiveRows()
    {
        using CatalogDbContext context = BuildContext();

        IEntityType entityType = context.Model.FindEntityType(typeof(ProductPhoto))!;
        IIndex index = entityType.GetIndexes()
            .Single(candidate => candidate.GetDatabaseName() == GroupIndex);

        index.IsUnique.Should().BeTrue();
        index.Properties.Select(property => property.Name)
            .Should().Equal("TenantId", "ProductId", "GroupId", "SizeVariant");
        index.GetFilter().Should().Be("\"Status\" <> 3");
    }

    [Fact]
    public void Model_GroupIdIsRequired()
    {
        using CatalogDbContext context = BuildContext();

        IEntityType entityType = context.Model.FindEntityType(typeof(ProductPhoto))!;
        IProperty property = entityType.FindProperty(nameof(ProductPhoto.GroupId))!;

        property.IsNullable.Should().BeFalse();
    }

    private static List<MigrationOperation> CollectUpOperations()
    {
        MigrationBuilder builder = new MigrationBuilder("Npgsql.EntityFrameworkCore.PostgreSQL");
        new ExposedMigration().ApplyUp(builder);

        return builder.Operations.ToList();
    }

    private static int IndexOf<T>(List<MigrationOperation> operations, Func<T, bool> predicate)
        where T : MigrationOperation
    {
        for (int i = 0; i < operations.Count; i++)
        {
            if (operations[i] is T typed && predicate(typed))
            {
                return i;
            }
        }

        return -1;
    }

    private static List<int> IndicesOf<T>(List<MigrationOperation> operations, Func<T, bool> predicate)
        where T : MigrationOperation
    {
        List<int> indices = new List<int>();

        for (int i = 0; i < operations.Count; i++)
        {
            if (operations[i] is T typed && predicate(typed))
            {
                indices.Add(i);
            }
        }

        return indices;
    }

    private static CatalogDbContext BuildContext()
    {
        DbContextOptions<CatalogDbContext> options = new DbContextOptionsBuilder<CatalogDbContext>()
            .UseInMemoryDatabase("product-photo-group-id-" + Guid.NewGuid())
            .Options;

        Mock<ITenantContext> tenantContext = new Mock<ITenantContext>();
        tenantContext.Setup(c => c.TenantId).Returns(Guid.NewGuid());

        return new CatalogDbContext(options, tenantContext.Object);
    }

    private sealed class ExposedMigration : product_photo_group_id
    {
        public void ApplyUp(MigrationBuilder builder)
        {
            Up(builder);
        }
    }
}
