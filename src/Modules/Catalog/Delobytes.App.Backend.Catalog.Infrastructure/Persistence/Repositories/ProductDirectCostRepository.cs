using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Delobytes.App.Backend.Catalog.Infrastructure.Persistence.Repositories;

public class ProductDirectCostRepository : IProductDirectCostRepository
{
    private readonly CatalogDbContext _context;

    public ProductDirectCostRepository(CatalogDbContext context)
    {
        _context = context;
    }

    public Task<ProductDirectCost?> GetByIdAsync(Guid id, CancellationToken ct)
    {
        return _context.ProductDirectCosts.FirstOrDefaultAsync(cost => cost.Id == id, ct);
    }

    public Task<ProductDirectCost?> GetOpenByProductIdAsync(Guid productId, CancellationToken ct)
    {
        return _context.ProductDirectCosts
            .Where(cost => cost.ProductId == productId && cost.ValidTo == null)
            .OrderByDescending(cost => cost.ValidFrom)
            .FirstOrDefaultAsync(ct);
    }

    public async Task<IReadOnlyList<ProductDirectCost>> GetHistoryByProductIdAsync(Guid productId, CancellationToken ct)
    {
        return await _context.ProductDirectCosts
            .Where(cost => cost.ProductId == productId)
            .OrderByDescending(cost => cost.ValidFrom)
            .ThenByDescending(cost => cost.CreatedAt)
            .ToListAsync(ct);
    }

    public Task<ProductDirectCost?> GetEffectiveAtAsync(Guid productId, DateOnly asOf, CancellationToken ct)
    {
        // The upper bound is what keeps a superseded figure out: without it, the version entered
        // last year would still price every later date. The interval is half-open -- ValidTo is the
        // first date on which the figure no longer applies.
        return _context.ProductDirectCosts
            .Where(cost => cost.ProductId == productId
                && cost.ValidFrom <= asOf
                && (cost.ValidTo == null || asOf < cost.ValidTo))
            .OrderByDescending(cost => cost.ValidFrom)
            .ThenByDescending(cost => cost.CreatedAt)
            .FirstOrDefaultAsync(ct);
    }

    public void Add(ProductDirectCost cost)
    {
        _context.ProductDirectCosts.Add(cost);
    }

    public Task<int> SaveChangesAsync(CancellationToken ct)
    {
        return _context.SaveChangesWithConflictTranslationAsync(ct);
    }
}
