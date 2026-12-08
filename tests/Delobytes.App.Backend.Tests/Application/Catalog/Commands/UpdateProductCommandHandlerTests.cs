using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Catalog.Application.Commands.Products;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Application.Queries.Products;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Domain.Enums;
using FluentAssertions;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Tests.Application.Catalog.Commands;

/// <summary>
/// Tests for UpdateProductCommandHandler and UpdateProductCommandValidator.
///
/// The behaviour under test is the partial-update contract: an omitted field stays untouched, so
/// the SKU of a marketplace-linked product can be renamed without the form having to resend --
/// and therefore risk overwriting -- the Name/Description/Barcodes/PackingUnit that the import
/// owns.
/// </summary>
public class UpdateProductCommandHandlerTests
{
    private readonly Guid _tenantId = Guid.NewGuid();

    [Fact]
    public async Task Handle_SkuOnly_LeavesEveryOtherFieldUntouched()
    {
        // Arrange: the linked-product case -- the form sends only the SKU.
        Product product = BuildProduct();
        Mock<IProductRepository> repositoryMock = BuildRepositoryMock(product);
        UpdateProductCommandHandler handler = new UpdateProductCommandHandler(repositoryMock.Object);

        UpdateProductCommand command = new UpdateProductCommand
        {
            Id = product.Id,
            Sku = "NEW-SKU",
        };

        // Act
        await handler.Handle(command, CancellationToken.None);

        // Assert
        product.Sku.Should().Be("NEW-SKU");
        product.Name.Should().Be("Original name");
        product.Description.Should().Be("Original description");
        product.Barcodes.Should().HaveCount(1);
        product.Barcodes.Should().ContainSingle(b => b.Value == "4600000000001");
        product.PackingUnits.Should().HaveCount(1);
        product.PackingUnits.Should().ContainSingle(pu => pu.LengthCm == 10m);

        repositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_SkuOnly_DoesNotClearBarcodes()
    {
        // Arrange: Barcodes == null must not be read as "the user cleared the list".
        // The previous contract treated null and [] as equivalent, which would have wiped every
        // barcode of a linked product on an SKU-only save.
        Product product = BuildProduct();
        Mock<IProductRepository> repositoryMock = BuildRepositoryMock(product);
        UpdateProductCommandHandler handler = new UpdateProductCommandHandler(repositoryMock.Object);

        // Act
        await handler.Handle(
            new UpdateProductCommand { Id = product.Id, Sku = "NEW-SKU" },
            CancellationToken.None);

        // Assert
        product.Barcodes.Should().NotBeEmpty();
        product.Barcodes.Should().ContainSingle(b => b.Value == "4600000000001");
    }

    [Fact]
    public async Task Handle_SkuIsTrimmed()
    {
        // Arrange
        Product product = BuildProduct();
        Mock<IProductRepository> repositoryMock = BuildRepositoryMock(product);
        UpdateProductCommandHandler handler = new UpdateProductCommandHandler(repositoryMock.Object);

        // Act
        await handler.Handle(
            new UpdateProductCommand { Id = product.Id, Sku = "  NEW-SKU  " },
            CancellationToken.None);

        // Assert: the unique index compares exact strings, so stray whitespace would otherwise
        // create a second SKU that looks identical to a human.
        product.Sku.Should().Be("NEW-SKU");
    }

    [Fact]
    public async Task Handle_NameUnchangedWhenSkuOnlyUpdate()
    {
        // Arrange
        Product product = BuildProduct();
        Mock<IProductRepository> repositoryMock = BuildRepositoryMock(product);
        UpdateProductCommandHandler handler = new UpdateProductCommandHandler(repositoryMock.Object);

        // Act
        await handler.Handle(
            new UpdateProductCommand { Id = product.Id, Name = "Renamed" },
            CancellationToken.None);

        // Assert
        product.Name.Should().Be("Renamed");
        product.Sku.Should().Be("OLD-SKU");
    }

    [Fact]
    public async Task Handle_DescriptionSentAsEmptyString_ClearsIt()
    {
        // Arrange: an empty string is a value, not an omission -- it is how the form clears the
        // field. Only null means "leave as is".
        Product product = BuildProduct();
        Mock<IProductRepository> repositoryMock = BuildRepositoryMock(product);
        UpdateProductCommandHandler handler = new UpdateProductCommandHandler(repositoryMock.Object);

        // Act
        await handler.Handle(
            new UpdateProductCommand { Id = product.Id, Description = "   " },
            CancellationToken.None);

        // Assert
        product.Description.Should().BeNull();
    }

    [Fact]
    public async Task Handle_NotFound_ReturnsNotFoundAndDoesNotSave()
    {
        // Arrange
        Product product = BuildProduct();
        Mock<IProductRepository> repositoryMock = BuildRepositoryMock(product);
        UpdateProductCommandHandler handler = new UpdateProductCommandHandler(repositoryMock.Object);

        // Act
        Func<Task> act = () => handler.Handle(
            new UpdateProductCommand { Id = Guid.NewGuid(), Sku = "NEW-SKU" },
            CancellationToken.None);

        // Assert
        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(CatalogErrorCodes.ProductNotFound);
        product.Sku.Should().Be("OLD-SKU");
        repositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_DeletedProduct_ReturnsNotFoundAndDoesNotSave()
    {
        // Arrange
        Product product = BuildProduct(ProductStatus.Deleted);
        Mock<IProductRepository> repositoryMock = BuildRepositoryMock(product);
        UpdateProductCommandHandler handler = new UpdateProductCommandHandler(repositoryMock.Object);

        // Act
        Func<Task> act = () => handler.Handle(
            new UpdateProductCommand { Id = product.Id, Sku = "NEW-SKU" },
            CancellationToken.None);

        // Assert
        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(CatalogErrorCodes.ProductNotFound);
        product.Sku.Should().Be("OLD-SKU");
        repositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_AllFieldsSupplied_WritesAllOfThem()
    {
        // Arrange: the manual-product case.
        Product product = BuildProduct();
        Mock<IProductRepository> repositoryMock = BuildRepositoryMock(product);
        UpdateProductCommandHandler handler = new UpdateProductCommandHandler(repositoryMock.Object);

        UpdateProductCommand command = new UpdateProductCommand
        {
            Id = product.Id,
            Sku = "NEW-SKU",
            Name = "New name",
            Description = "New description",
            Barcodes = new List<ProductBarcodeDto>
            {
                new ProductBarcodeDto { Value = "1111111111111", IsDefault = true },
            },
            PackingUnit = new PackingUnitDto
            {
                LengthCm = 20m,
                WidthCm = 30m,
                HeightCm = 40m,
                WeightKg = 2m,
            },
        };

        // Act
        await handler.Handle(command, CancellationToken.None);

        // Assert
        product.Sku.Should().Be("NEW-SKU");
        product.Name.Should().Be("New name");
        product.Description.Should().Be("New description");
        product.Barcodes.Should().ContainSingle(b => b.Value == "1111111111111");
        product.PackingUnits.Should().ContainSingle(pu => pu.LengthCm == 20m && pu.WeightKg == 2m);
    }

    [Fact]
    public void Validator_RejectsEmptySku()
    {
        // Arrange: an empty SKU is rejected rather than read as "clear the SKU" -- the column is
        // required, and the field is the whole point of the form.
        UpdateProductCommandValidator validator = new UpdateProductCommandValidator();

        // Act
        FluentValidation.Results.ValidationResult result = validator.Validate(
            new UpdateProductCommand { Id = Guid.NewGuid(), Sku = "   " });

        // Assert
        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == nameof(UpdateProductCommand.Sku));
    }

    [Fact]
    public void Validator_AllowsAbsentSku()
    {
        // Arrange: null means "field not sent", which a partial update must accept.
        UpdateProductCommandValidator validator = new UpdateProductCommandValidator();

        // Act
        FluentValidation.Results.ValidationResult result = validator.Validate(
            new UpdateProductCommand { Id = Guid.NewGuid(), Name = "Only the name" });

        // Assert
        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validator_RejectsSkuLongerThanColumnLimit()
    {
        // Arrange: mirrors ProductConfiguration Sku HasMaxLength(100).
        UpdateProductCommandValidator validator = new UpdateProductCommandValidator();

        // Act
        FluentValidation.Results.ValidationResult result = validator.Validate(
            new UpdateProductCommand { Id = Guid.NewGuid(), Sku = new string('X', 101) });

        // Assert
        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == nameof(UpdateProductCommand.Sku));
    }

    [Fact]
    public void Validator_RejectsEmptyName()
    {
        // Arrange
        UpdateProductCommandValidator validator = new UpdateProductCommandValidator();

        // Act
        FluentValidation.Results.ValidationResult result = validator.Validate(
            new UpdateProductCommand { Id = Guid.NewGuid(), Name = string.Empty });

        // Assert
        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == nameof(UpdateProductCommand.Name));
    }

    [Fact]
    public async Task Handle_PackingUnitUpdate_WritesOnlyTheCanonicalRow()
    {
        // Arrange
        Product product = BuildProduct();
        Guid channelId = Guid.NewGuid();

        PackingUnit channelUnit = new PackingUnit
        {
            Id = Guid.NewGuid(),
            ProductId = product.Id,
            ChannelId = channelId,
            LengthCm = 40m,
            WidthCm = 50m,
            HeightCm = 60m,
            WeightKg = 2m,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow.AddDays(-5),
        };

        product.PackingUnits.Add(channelUnit);

        Mock<IProductRepository> repositoryMock = BuildRepositoryMock(product);
        UpdateProductCommandHandler handler = new UpdateProductCommandHandler(repositoryMock.Object);

        // Act
        await handler.Handle(
            new UpdateProductCommand
            {
                Id = product.Id,
                PackingUnit = new PackingUnitDto { LengthCm = 11m, WidthCm = 12m, HeightCm = 13m, WeightKg = 3m },
            },
            CancellationToken.None);

        // Assert
        PackingUnit canonical = product.PackingUnits.Single(unit => unit.ChannelId == null);
        canonical.LengthCm.Should().Be(11m);
        canonical.WidthCm.Should().Be(12m);
        canonical.HeightCm.Should().Be(13m);
        canonical.WeightKg.Should().Be(3m);

        channelUnit.LengthCm.Should().Be(40m, "the channel row is owned by the import");
        channelUnit.WidthCm.Should().Be(50m);
        channelUnit.HeightCm.Should().Be(60m);
        channelUnit.WeightKg.Should().Be(2m);
    }

    [Fact]
    public async Task Handle_PackingUnitUpdateWithoutCanonicalRow_AppendsOne()
    {
        // Arrange: the product was imported from a card that reported no dimensions, so it holds
        // only a channel row; a manual save is its first chance to get canonical dimensions.
        Product product = BuildProduct();
        product.PackingUnits.Clear();

        product.PackingUnits.Add(new PackingUnit
        {
            Id = Guid.NewGuid(),
            ProductId = product.Id,
            ChannelId = Guid.NewGuid(),
            LengthCm = 40m,
            WidthCm = 50m,
            HeightCm = 60m,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow.AddDays(-5),
        });

        Mock<IProductRepository> repositoryMock = BuildRepositoryMock(product);
        UpdateProductCommandHandler handler = new UpdateProductCommandHandler(repositoryMock.Object);

        // Act
        await handler.Handle(
            new UpdateProductCommand
            {
                Id = product.Id,
                PackingUnit = new PackingUnitDto { LengthCm = 5m, WidthCm = 6m, HeightCm = 7m },
            },
            CancellationToken.None);

        // Assert
        product.PackingUnits.Should().HaveCount(2);

        PackingUnit canonical = product.PackingUnits.Single(unit => unit.ChannelId == null);
        canonical.LengthCm.Should().Be(5m);
        canonical.WidthCm.Should().Be(6m);
        canonical.HeightCm.Should().Be(7m);
        canonical.IsActive.Should().BeTrue();
    }

    private static Product BuildProduct(ProductStatus status = ProductStatus.Active)
    {
        Product product = new Product
        {
            Id = Guid.NewGuid(),
            Sku = "OLD-SKU",
            Name = "Original name",
            Description = "Original description",
            CreationSource = CreationSource.WildberriesImport,
            CreatedAt = DateTimeOffset.UtcNow.AddDays(-10),
        };

        if (status == ProductStatus.Deleted)
        {
            product.TryCompleteDeletion(DateTimeOffset.UtcNow);
        }

        product.Barcodes.Add(new ProductBarcode
        {
            Id = Guid.NewGuid(),
            ProductId = product.Id,
            Value = "4600000000001",
            Type = "wildberries",
            IsDefault = true,
        });

        product.PackingUnits.Add(new PackingUnit
        {
            Id = Guid.NewGuid(),
            ProductId = product.Id,
            LengthCm = 10m,
            WidthCm = 15m,
            HeightCm = 20m,
            WeightKg = 1m,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow.AddDays(-10),
        });

        return product;
    }

    private static Mock<IProductRepository> BuildRepositoryMock(Product product)
    {
        Mock<IProductRepository> repositoryMock = new Mock<IProductRepository>();

        repositoryMock
            .Setup(r => r.GetByIdAsync(product.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(product);

        repositoryMock
            .Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        return repositoryMock;
    }
}
