using Delobytes.App.Backend.Catalog.Application.Interfaces;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Application.Products;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Domain.Enums;
using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Contracts.Errors;
using FluentValidation;
using MediatR;

namespace Delobytes.App.Backend.Catalog.Application.Commands.ProductPhotos;

/// <summary>Reorders the photos of the product's canonical gallery.</summary>
public class ReorderProductPhotosCommand : IRequest<ProductPhotosResponse>, IRequireRole
{
    /// <inheritdoc/>
    public Role[] AllowedRoles => new[] { Role.Manager, Role.Administrator };

    /// <summary>Gets or sets the product identifier.</summary>
    public Guid ProductId { get; set; }

    /// <summary>Gets or sets every live photo group in the new order.</summary>
    public List<Guid> GroupIds { get; set; } = new List<Guid>();
}

/// <summary>Validates a reorder request.</summary>
public class ReorderProductPhotosCommandValidator : AbstractValidator<ReorderProductPhotosCommand>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ReorderProductPhotosCommandValidator"/> class.
    /// </summary>
    public ReorderProductPhotosCommandValidator()
    {
        RuleFor(x => x.ProductId).NotEmpty();
        RuleFor(x => x.GroupIds).NotNull();
        RuleFor(x => x.GroupIds).Must(ids => ids.Distinct().Count() == ids.Count)
            .WithMessage("Порядок фотографий не должен содержать повторов.");
    }
}

/// <summary>Handles photo reordering.</summary>
public class ReorderProductPhotosCommandHandler : IRequestHandler<ReorderProductPhotosCommand, ProductPhotosResponse>
{
    private readonly IProductRepository _repository;
    private readonly IManualProductPhotoService _photoService;
    private readonly IProductPhotoService _urlService;

    /// <summary>
    /// Initializes a new instance of the <see cref="ReorderProductPhotosCommandHandler"/> class.
    /// </summary>
    /// <param name="repository">Product repository.</param>
    /// <param name="photoService">Manual gallery service.</param>
    /// <param name="urlService">Public URL resolver.</param>
    public ReorderProductPhotosCommandHandler(
        IProductRepository repository,
        IManualProductPhotoService photoService,
        IProductPhotoService urlService)
    {
        _repository = repository;
        _photoService = photoService;
        _urlService = urlService;
    }

    /// <inheritdoc/>
    public async Task<ProductPhotosResponse> Handle(
        ReorderProductPhotosCommand request,
        CancellationToken cancellationToken)
    {
        Product? product = await _repository.GetWithPhotosByIdAsync(request.ProductId, cancellationToken);

        if (product == null || product.Status == ProductStatus.Deleted)
        {
            throw new AppException(CatalogErrorCodes.ProductNotFound);
        }

        await _photoService.ReorderAsync(product, request.GroupIds, cancellationToken);

        return ProductPhotoMapper.Map(product, _urlService);
    }
}
