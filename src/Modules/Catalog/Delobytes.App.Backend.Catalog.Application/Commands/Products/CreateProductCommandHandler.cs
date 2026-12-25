using Delobytes.App.Backend.Catalog.Application.Interfaces;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Stores;
using Delobytes.App.Backend.Catalog.Application.Numbering;
using Delobytes.App.Backend.Catalog.Application.Queries.Products;
using Delobytes.App.Backend.Catalog.Domain;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Domain.Enums;
using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Identity;
using MediatR;

namespace Delobytes.App.Backend.Catalog.Application.Commands.Products;

public class CreateProductCommand : IRequest<CreateProductResponse>, IRequireRole
{
    /// <inheritdoc/>
    public Role[] AllowedRoles => new[] { Role.Manager, Role.Administrator };

    public string Sku { get; set; } = default!;

    public string Name { get; set; } = default!;

    public string? Description { get; set; }

    public List<ProductBarcodeDto>? Barcodes { get; set; }

    public PackingUnitDto? PackingUnit { get; set; }
}

public class CreateProductResponse
{
    public Guid Id { get; set; }

    public string Code { get; set; } = default!;
}

public class CreateProductCommandHandler : IRequestHandler<CreateProductCommand, CreateProductResponse>
{
    private readonly IProductRepository _repository;
    private readonly IProductReadStore _readStore;
    private readonly INumberingSchemeProvider _numberingSchemes;
    private readonly INumberAllocator _numberAllocator;
    private readonly ICatalogTransactionFactory _transactionFactory;
    private readonly TimeProvider _timeProvider;

    public CreateProductCommandHandler(
        IProductRepository repository,
        IProductReadStore readStore,
        INumberingSchemeProvider numberingSchemes,
        INumberAllocator numberAllocator,
        ICatalogTransactionFactory transactionFactory,
        TimeProvider timeProvider)
    {
        _repository = repository;
        _readStore = readStore;
        _numberingSchemes = numberingSchemes;
        _numberAllocator = numberAllocator;
        _transactionFactory = transactionFactory;
        _timeProvider = timeProvider;
    }

    public async Task<CreateProductResponse> Handle(CreateProductCommand request, CancellationToken cancellationToken)
    {
        await using ICatalogTransaction transaction = await _transactionFactory.BeginAsync(cancellationToken);

        try
        {
            // Allocated inside the transaction, so the number becomes durable only together with
            // the product; a create rejected later in this method rolls the counter back with it.
            NumberingScheme scheme = await _numberingSchemes.GetDefaultProductSchemeAsync(cancellationToken);
            string code = await _numberAllocator.AllocateAsync(scheme.Id, cancellationToken);

            if (await _readStore.SkuExistsAsync(request.Sku, cancellationToken))
            {
                throw new AppException(CatalogErrorCodes.ProductSkuConflict);
            }

            // The identity is created here rather than at save time because the barcode and packing
            // unit rows below are keyed by it before the product is tracked.
            Product product = new Product
            {
                Id = EntityId.New(),
                Code = code,
                Sku = request.Sku,
                Name = request.Name,
                Description = request.Description
            };

            if (request.Barcodes != null)
            {
                foreach (ProductBarcodeDto dto in request.Barcodes)
                {
                    product.Barcodes.Add(new ProductBarcode
                    {
                        ProductId = product.Id,
                        Value = dto.Value,
                        IsDefault = dto.IsDefault
                    });
                }
            }

            if (request.PackingUnit != null)
            {
                product.PackingUnits.Add(new PackingUnit
                {
                    ProductId = product.Id,
                    LengthCm = request.PackingUnit.LengthCm,
                    WidthCm = request.PackingUnit.WidthCm,
                    HeightCm = request.PackingUnit.HeightCm,
                    WeightKg = request.PackingUnit.WeightKg,
                    IsActive = true,
                    CreatedAt = _timeProvider.GetUtcNow(),
                });
            }

            _repository.Add(product);
            await _repository.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return new CreateProductResponse { Id = product.Id, Code = product.Code };
        }
        catch
        {
            // Cancellation must not prevent the rollback: a cancelled token here would leave the
            // allocation and the transaction open until the scope is disposed.
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
    }
}
