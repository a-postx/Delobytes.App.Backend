using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Catalog.Api.Controllers;
using Delobytes.App.Backend.Catalog.Application.Commands.ProductPhotos;
using Delobytes.App.Backend.Catalog.Application.Products;
using Delobytes.App.Backend.Catalog.Contracts.Errors;
using Delobytes.App.Backend.Catalog.Application.Services;
using Delobytes.App.Backend.Contracts.Errors;
using FluentAssertions;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Tests.Application.Controllers;

/// <summary>
/// Mapping tests for the product photo endpoints under api/catalogs/products/{id}/photos.
/// </summary>
public class ProductsControllerPhotosTests
{
    private readonly Mock<IMediator> _mediator = new Mock<IMediator>();

    [Fact]
    public async Task UploadPhoto_MapsProductIdFileNameAndBytes()
    {
        Guid productId = Guid.NewGuid();
        ProductPhotosResponse expected = new ProductPhotosResponse();
        byte[] content = new byte[] { 1, 2, 3 };
        byte[]? received = null;
        _mediator
            .Setup(m => m.Send(It.IsAny<UploadProductPhotoCommand>(), It.IsAny<CancellationToken>()))
            .Callback<IRequest<ProductPhotosResponse>, CancellationToken>((request, _) =>
            {
                UploadProductPhotoCommand command = (UploadProductPhotoCommand)request;
                using MemoryStream copy = new MemoryStream();
                command.Content.CopyTo(copy);
                received = copy.ToArray();
            })
            .ReturnsAsync(expected);

        UploadProductPhotoRequest request = new UploadProductPhotoRequest
        {
            File = new FormFile(new MemoryStream(content), 0, content.Length, "file", "photo.png"),
        };

        ActionResult<ProductPhotosResponse> result = await BuildController().UploadPhoto(
            productId,
            request,
            CancellationToken.None);

        result.Result.Should().BeOfType<OkObjectResult>();
        result.Result.Should().BeOfType<OkObjectResult>().Which.Value.Should().BeSameAs(expected);
        _mediator.Verify(
            m => m.Send(
                It.Is<UploadProductPhotoCommand>(c =>
                    c.ProductId == productId
                    && c.FileName == "photo.png"
                    && c.Content != null),
                It.IsAny<CancellationToken>()),
            Times.Once);
        received.Should().Equal(content);
    }

    [Fact]
    public async Task UploadPhoto_MissingFile_RejectsWithInvalidImage()
    {
        Func<Task> act = () => BuildController().UploadPhoto(
            Guid.NewGuid(),
            new UploadProductPhotoRequest(),
            CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(CatalogErrorCodes.ProductPhotoInvalidImage);
    }

    [Fact]
    public async Task UploadPhoto_EmptyFile_RejectsWithInvalidImage()
    {
        UploadProductPhotoRequest request = new UploadProductPhotoRequest
        {
            File = new FormFile(new MemoryStream(), 0, 0, "file", "empty.png"),
        };

        Func<Task> act = () => BuildController().UploadPhoto(Guid.NewGuid(), request, CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(CatalogErrorCodes.ProductPhotoInvalidImage);
    }

    [Fact]
    public async Task UploadPhoto_FileAboveLimit_RejectsWithTooLargeWithoutReading()
    {
        UploadProductPhotoRequest request = new UploadProductPhotoRequest
        {
            File = new FakeFormFile(ManualProductPhotoService.MaxUploadBytes + 1),
        };

        Func<Task> act = () => BuildController().UploadPhoto(Guid.NewGuid(), request, CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(CatalogErrorCodes.ProductPhotoTooLarge);
        _mediator.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task DeletePhoto_MapsProductAndGroupIds()
    {
        Guid productId = Guid.NewGuid();
        Guid groupId = Guid.NewGuid();
        ProductPhotosResponse expected = new ProductPhotosResponse();
        _mediator
            .Setup(m => m.Send(It.IsAny<DeleteProductPhotoCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(expected);

        ActionResult<ProductPhotosResponse> result = await BuildController().DeletePhoto(
            productId,
            groupId,
            CancellationToken.None);

        result.Result.Should().BeOfType<OkObjectResult>().Which.Value.Should().BeSameAs(expected);
        _mediator.Verify(
            m => m.Send(
                It.Is<DeleteProductPhotoCommand>(c => c.ProductId == productId && c.GroupId == groupId),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ReorderPhotos_MapsGroupIds()
    {
        Guid productId = Guid.NewGuid();
        List<Guid> groupIds = new List<Guid> { Guid.NewGuid(), Guid.NewGuid() };
        ProductPhotosResponse expected = new ProductPhotosResponse();
        _mediator
            .Setup(m => m.Send(It.IsAny<ReorderProductPhotosCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(expected);

        ActionResult<ProductPhotosResponse> result = await BuildController().ReorderPhotos(
            productId,
            new ReorderProductPhotosRequest { GroupIds = groupIds },
            CancellationToken.None);

        result.Result.Should().BeOfType<OkObjectResult>().Which.Value.Should().BeSameAs(expected);
        _mediator.Verify(
            m => m.Send(
                It.Is<ReorderProductPhotosCommand>(c =>
                    c.ProductId == productId
                    && c.GroupIds.SequenceEqual(groupIds)),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    private ProductsController BuildController()
    {
        return new ProductsController(_mediator.Object);
    }

    private sealed class FakeFormFile : IFormFile
    {
        private readonly long _length;

        public FakeFormFile(long length)
        {
            _length = length;
        }

        public string ContentType => "image/png";

        public string ContentDisposition => "form-data; name=\"file\"; filename=\"huge.png\"";

        public IHeaderDictionary Headers => new HeaderDictionary();

        public long Length => _length;

        public string Name => "file";

        public string FileName => "huge.png";

        public void CopyTo(Stream target)
        {
            throw new NotSupportedException();
        }

        public Task CopyToAsync(Stream target, CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }

        public Stream OpenReadStream()
        {
            throw new NotSupportedException();
        }
    }
}
