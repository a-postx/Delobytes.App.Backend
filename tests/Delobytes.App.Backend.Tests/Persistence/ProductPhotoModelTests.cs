using System;
using System.Linq;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Infrastructure.Persistence;
using Delobytes.App.Backend.Contracts.Interfaces;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Tests.Persistence;

/// <summary>
/// Guards the EF model invariants around product photo groups: one live photo per group and size
/// variant, and every photo must have a group id. Losing either setting silently weakens the
/// schema, so both are pinned independently of any migration.
/// </summary>
public class ProductPhotoModelTests
{
    private const string GroupIndex = "IX_ProductPhotos_TenantId_ProductId_GroupId_SizeVariant";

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

    private static CatalogDbContext BuildContext()
    {
        DbContextOptions<CatalogDbContext> options = new DbContextOptionsBuilder<CatalogDbContext>()
            .UseInMemoryDatabase("product-photo-group-id-" + Guid.NewGuid())
            .Options;

        Mock<ITenantContext> tenantContext = new Mock<ITenantContext>();
        tenantContext.Setup(c => c.TenantId).Returns(Guid.NewGuid());

        return new CatalogDbContext(options, tenantContext.Object);
    }
}
