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

/// <summary>Uploads a manually selected photo into the product's canonical gallery.</summary>
public class UploadProductPhotoCommand : IRequest<ProductPhotosResponse>, IRequireRole
{
    /// <inheritdoc/>
    public Role[] AllowedRoles => new[] { Role.Manager, Role.Administrator };

    /// <summary>Gets or sets the product identifier.</summary>
    public Guid ProductId { get; set; }

    /// <summary>Gets or sets the uploaded file name.</summary>
    public string FileName { get; set; } = string.Empty;

    /// <summary>Gets or sets the stream with the uploaded file contents.</summary>
    public Stream Content { get; set; } = Stream.Null;
}

/// <summary>Validates an upload before the image pipeline runs.</summary>
public class UploadProductPhotoCommandValidator : AbstractValidator<UploadProductPhotoCommand>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="UploadProductPhotoCommandValidator"/> class.
    /// </summary>
    public UploadProductPhotoCommandValidator()
    {
        RuleFor(x => x.ProductId).NotEmpty();
        RuleFor(x => x.FileName).MaximumLength(255);
        RuleFor(x => x.Content)
            .NotNull()
            .Must(content => content is not null && content.CanSeek && content.Length > 0)
            .WithMessage("Поток файла должен быть непустым и поддерживать позиционирование.");
    }
}

/// <summary>Handles manual photo uploads.</summary>
public class UploadProductPhotoCommandHandler : IRequestHandler<UploadProductPhotoCommand, ProductPhotosResponse>
{
    private readonly IProductRepository _repository;
    private readonly IManualProductPhotoService _photoService;
    private readonly IProductPhotoService _urlService;

    /// <summary>
    /// Initializes a new instance of the <see cref="UploadProductPhotoCommandHandler"/> class.
    /// </summary>
    /// <param name="repository">Product repository.</param>
    /// <param name="photoService">Manual gallery service.</param>
    /// <param name="urlService">Public URL resolver.</param>
    public UploadProductPhotoCommandHandler(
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
        UploadProductPhotoCommand request,
        CancellationToken cancellationToken)
    {
        Product? product = await _repository.GetWithPhotosByIdAsync(request.ProductId, cancellationToken);

        if (product == null || product.Status == ProductStatus.Deleted)
        {
            throw new AppException(CatalogErrorCodes.ProductNotFound);
        }

        await _photoService.AddAsync(product, request.FileName, request.Content, cancellationToken);

        return ProductPhotoMapper.Map(product, _urlService);
    }
}
