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

/// <summary>Removes one logical photo from the product's canonical gallery.</summary>
public class DeleteProductPhotoCommand : IRequest<ProductPhotosResponse>, IRequireRole
{
    /// <inheritdoc/>
    public Role[] AllowedRoles => new[] { Role.Manager, Role.Administrator };

    public Guid ProductId { get; set; }

    public Guid GroupId { get; set; }
}

public class DeleteProductPhotoCommandValidator : AbstractValidator<DeleteProductPhotoCommand>
{
    public DeleteProductPhotoCommandValidator()
    {
        RuleFor(x => x.ProductId).NotEmpty();
        RuleFor(x => x.GroupId).NotEmpty();
    }
}

public class DeleteProductPhotoCommandHandler : IRequestHandler<DeleteProductPhotoCommand, ProductPhotosResponse>
{
    private readonly IProductRepository _repository;
    private readonly IManualProductPhotoService _photoService;
    private readonly IProductPhotoService _urlService;

    /// <param name="repository">Product repository.</param>
    /// <param name="photoService">Manual gallery service.</param>
    /// <param name="urlService">Public URL resolver.</param>
    public DeleteProductPhotoCommandHandler(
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
        DeleteProductPhotoCommand request,
        CancellationToken cancellationToken)
    {
        Product? product = await _repository.GetWithPhotosByIdAsync(request.ProductId, cancellationToken);

        if (product == null || product.Status == ProductStatus.Deleted)
        {
            throw new AppException(CatalogErrorCodes.ProductNotFound);
        }

        await _photoService.RemoveAsync(product, request.GroupId, cancellationToken);

        return ProductPhotoMapper.Map(product, _urlService);
    }
}
