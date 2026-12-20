using Delobytes.App.Backend.Catalog.Application.Commands.ProductPhotos;
using Delobytes.App.Backend.Catalog.Application.Commands.Products;
using Delobytes.App.Backend.Catalog.Application.Products;
using Delobytes.App.Backend.Catalog.Application.Queries.Products;
using Delobytes.App.Backend.Catalog.Application.Services;
using Delobytes.App.Backend.Catalog.Contracts.Errors;
using Delobytes.App.Backend.Catalog.Domain.Enums;
using Delobytes.App.Backend.Contracts.Errors;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Delobytes.App.Backend.Catalog.Api.Controllers;

/// <summary>
/// CRUD and lifecycle endpoints for Products.
/// </summary>
[ApiController]
[Route("api/catalogs/products")]
[Authorize]
public class ProductsController : ControllerBase
{
    // Multipart boundaries and part headers sit on top of the file bytes, so the body limit must
    // leave room for them to let a file at MaxUploadBytes reach the controller's size check.
    private const int MultipartOverheadBytes = 64 * 1024;

    private readonly IMediator _mediator;

    public ProductsController(IMediator mediator)
    {
        _mediator = mediator;
    }

    /// <summary>
    /// Returns one page of products filtered by status and search term, sorted.
    /// Omitted status means all statuses; an omitted page means the first page — the endpoint
    /// never returns the whole catalog in one response.
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(GetProductsResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<GetProductsResponse>> GetAll(
        [FromQuery] ProductStatus? status,
        [FromQuery] string? search,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        [FromQuery] string? sortBy,
        [FromQuery] string? sortDir,
        [FromQuery] bool? includeCounts,
        [FromQuery] bool? includeWorkRateCoverage,
        CancellationToken cancellationToken)
    {
        GetProductsResponse response = await _mediator.Send(
            new GetProductsQuery
            {
                Status = status,
                Search = search,
                Page = page,
                PageSize = pageSize,
                SortBy = sortBy,
                SortDir = sortDir,
                IncludeCounts = includeCounts ?? false,
                IncludeWorkRateCoverage = includeWorkRateCoverage ?? false,
            },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>Gets the product by ID.</summary>
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<GetProductResponse>> GetById(Guid id, CancellationToken cancellationToken)
    {
        GetProductResponse response = await _mediator.Send(
            new GetProductQuery { Id = id },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Returns the channel-owned content of the product's marketplace cards — barcodes, photos and
    /// the dimensions each channel reports. Read when the channels tab is opened; the product card
    /// carries only the identity of each link.
    /// </summary>
    [HttpGet("{id:guid}/channel-links")]
    [ProducesResponseType(typeof(GetProductChannelLinksResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<GetProductChannelLinksResponse>> GetChannelLinks(
        Guid id,
        CancellationToken cancellationToken)
    {
        GetProductChannelLinksResponse response = await _mediator.Send(
            new GetProductChannelLinksQuery { ProductId = id },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>Creates a product.</summary>
    [HttpPost]
    public async Task<ActionResult<CreateProductResponse>> Create(
        [FromBody] CreateProductRequest request,
        CancellationToken cancellationToken)
    {
        CreateProductResponse response = await _mediator.Send(
            new CreateProductCommand
            {
                Sku = request.Sku,
                Name = request.Name,
                Description = request.Description,
                Barcodes = request.Barcodes,
                PackingUnit = request.PackingUnit,
            },
            cancellationToken);

        return CreatedAtAction(nameof(GetById), new { id = response.Id }, response);
    }

    /// <summary>
    /// Applies a partial update: fields omitted from the body (JSON null or absent) are left
    /// untouched, which lets a marketplace-linked product accept an SKU change while every other
    /// field keeps being driven by the import. An empty SKU is rejected with 422, and a SKU
    /// already taken within the tenant with 409 catalog.product.sku_conflict.
    /// </summary>
    [HttpPut("{id:guid}")]
    public async Task<ActionResult> Update(
        Guid id,
        [FromBody] UpdateProductRequest request,
        CancellationToken cancellationToken)
    {
        await _mediator.Send(
            new UpdateProductCommand
            {
                Id = id,
                Sku = request.Sku,
                Name = request.Name,
                Description = request.Description,
                Barcodes = request.Barcodes,
                PackingUnit = request.PackingUnit,
            },
            cancellationToken);

        return NoContent();
    }

    /// <summary>Uploads a photo into the product's canonical gallery.</summary>
    [HttpPost("{id:guid}/photos")]
    [RequestFormLimits(MultipartBodyLengthLimit = ManualProductPhotoService.MaxUploadBytes + MultipartOverheadBytes)]
    [RequestSizeLimit(ManualProductPhotoService.MaxUploadBytes + (1024 * 1024))]
    [ProducesResponseType(typeof(ProductPhotosResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<ProductPhotosResponse>> UploadPhoto(
        Guid id,
        [FromForm] UploadProductPhotoRequest request,
        CancellationToken cancellationToken)
    {
        IFormFile? file = request.File;

        if (file is null || file.Length == 0)
        {
            throw new AppException(CatalogErrorCodes.ProductPhotoInvalidImage);
        }

        if (file.Length > ManualProductPhotoService.MaxUploadBytes)
        {
            throw new AppException(CatalogErrorCodes.ProductPhotoTooLarge);
        }

        await using Stream content = file.OpenReadStream();

        ProductPhotosResponse response = await _mediator.Send(
            new UploadProductPhotoCommand
            {
                ProductId = id,
                FileName = file.FileName,
                Content = content,
            },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>Removes one logical photo from the product's canonical gallery.</summary>
    [HttpDelete("{id:guid}/photos/{groupId:guid}")]
    [ProducesResponseType(typeof(ProductPhotosResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<ProductPhotosResponse>> DeletePhoto(
        Guid id,
        Guid groupId,
        CancellationToken cancellationToken)
    {
        ProductPhotosResponse response = await _mediator.Send(
            new DeleteProductPhotoCommand
            {
                ProductId = id,
                GroupId = groupId,
            },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>Reorders the photos of the product's canonical gallery.</summary>
    [HttpPut("{id:guid}/photos/order")]
    [ProducesResponseType(typeof(ProductPhotosResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<ProductPhotosResponse>> ReorderPhotos(
        Guid id,
        [FromBody] ReorderProductPhotosRequest request,
        CancellationToken cancellationToken)
    {
        ProductPhotosResponse response = await _mediator.Send(
            new ReorderProductPhotosCommand
            {
                ProductId = id,
                GroupIds = request.GroupIds,
            },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>Adds the product to archive.</summary>
    [HttpPost("{id:guid}/archive")]
    public async Task<ActionResult> Archive(Guid id, CancellationToken cancellationToken)
    {
        await _mediator.Send(
            new ArchiveProductCommand { ProductId = id },
            cancellationToken);

        return NoContent();
    }

    /// <summary>Restores an Archived or DeletionFailed product to Active. Synchronous.</summary>
    [HttpPost("{id:guid}/restore")]
    public async Task<ActionResult> Restore(Guid id, CancellationToken cancellationToken)
    {
        await _mediator.Send(
            new RestoreProductCommand { ProductId = id },
            cancellationToken);

        return NoContent();
    }

    /// <summary>
    /// Initiates asynchronous product deletion.
    /// Returns 202 Accepted immediately. Clients should poll GET {id}/deletion-status
    /// to monitor progress (recommended: exponential backoff 1s → 2s → 3s → 5s → 10s).
    /// Products with linked orders are denied deletion (status becomes DeletionFailed).
    /// </summary>
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> RequestDeletion(Guid id, CancellationToken cancellationToken)
    {
        RequestProductDeletionResponse response = await _mediator.Send(
            new RequestProductDeletionCommand { ProductId = id },
            cancellationToken);

        return Accepted(new { productId = response.ProductId });
    }

    /// <summary>
    /// Returns the current deletion status for a product.
    /// Poll this endpoint after calling DELETE to monitor progress.
    /// </summary>
    [HttpGet("{id:guid}/deletion-status")]
    public async Task<ActionResult<GetProductDeletionStatusResponse>> GetDeletionStatus(
        Guid id,
        CancellationToken cancellationToken)
    {
        GetProductDeletionStatusResponse response = await _mediator.Send(
            new GetProductDeletionStatusQuery { ProductId = id },
            cancellationToken);

        return Ok(response);
    }
}

/// <summary>
/// Body of a product creation. SKU and name are mandatory, as the entity requires both.
/// </summary>
public class CreateProductRequest
{
    public string Sku { get; set; } = default!;

    public string Name { get; set; } = default!;

    public string? Description { get; set; }

    public List<ProductBarcodeDto>? Barcodes { get; set; }

    public PackingUnitDto? PackingUnit { get; set; }
}

/// <summary>
/// Body of a partial product update. Every property is optional and a null means "leave as is":
/// an omitted SKU is not an empty SKU, and an omitted Name is not a request to blank the product.
/// </summary>
public class UpdateProductRequest
{
    public string? Sku { get; set; }

    public string? Name { get; set; }

    public string? Description { get; set; }

    public List<ProductBarcodeDto>? Barcodes { get; set; }

    public PackingUnitDto? PackingUnit { get; set; }
}

/// <summary>Multipart body of a product photo upload.</summary>
public class UploadProductPhotoRequest
{
    public IFormFile? File { get; set; }
}

/// <summary>Body of a photo reorder request: every live photo group in the new order.</summary>
public class ReorderProductPhotosRequest
{
    public List<Guid> GroupIds { get; set; } = new List<Guid>();
}
