using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Delobytes.App.Backend.Catalog.Infrastructure.Persistence.Repositories;

public class ProductRepository : IProductRepository
{
    private readonly CatalogDbContext _context;

    public ProductRepository(CatalogDbContext context)
    {
        _context = context;
    }

    public Task<Product?> GetByIdAsync(Guid id, CancellationToken ct)
    {
        // Only the product row: lifecycle transitions change scalar columns and never read a
        // collection, so joining the card graph here would be pure over-fetch.
        return _context.Products.FirstOrDefaultAsync(p => p.Id == id, ct);
    }

    public Task<Product?> GetWithBarcodesAndPackingUnitsByIdAsync(Guid id, CancellationToken ct)
    {
        // Tracked on purpose: the update command mutates the barcode set and the canonical packing
        // unit and relies on SaveChanges. Two collections on one query multiply their rows
        // together; a split query keeps each read separate.
        return _context.Products
            .Include(p => p.Barcodes)
            .Include(p => p.PackingUnits)
            .AsSplitQuery()
            .FirstOrDefaultAsync(p => p.Id == id, ct);
    }

    public Task<Product?> GetWithPhotosByIdAsync(Guid id, CancellationToken ct)
    {
        // Tracked on purpose: photo commands append to or modify the gallery and rely on
        // SaveChanges. The other card collections are not needed and stay out of the tracker.
        return _context.Products
            .Include(p => p.Photos)
            .FirstOrDefaultAsync(p => p.Id == id, ct);
    }

    public Task<Product?> GetWithChannelProductsByIdAsync(Guid id, CancellationToken ct)
    {
        // A deletion request only checks the presence and identities of the channel links; photos
        // are read by GetWithPhotosByIdAsync when the deletion is completed.
        return _context.Products
            .Include(p => p.ChannelProducts)
            .FirstOrDefaultAsync(p => p.Id == id, ct);
    }

    public void Add(Product product)
    {
        _context.Products.Add(product);
    }

    public async Task<int> SaveChangesAsync(CancellationToken ct)
    {
        // Concurrency and unique-constraint violations surface as 409 with a domain code,
        // not as a raw DbUpdateException that middleware can only render as 500.
        return await _context.SaveChangesWithConflictTranslationAsync(ct);
    }
}
