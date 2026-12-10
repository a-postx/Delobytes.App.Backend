using Delobytes.App.Backend.Catalog.Application.Exceptions;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Contracts.Errors;
using Microsoft.EntityFrameworkCore;

namespace Delobytes.App.Backend.Catalog.Infrastructure.Persistence.Repositories;

public class ComponentPriceRepository : IComponentPriceRepository
{
    private readonly CatalogDbContext _context;

    public ComponentPriceRepository(CatalogDbContext context)
    {
        _context = context;
    }

    public Task<ComponentPrice?> GetActiveByComponentIdAsync(Guid componentId, CancellationToken ct)
    {
        return _context.ComponentPrices
            .Include(p => p.Supplier)
            .FirstOrDefaultAsync(p => p.ComponentId == componentId && p.IsActive, ct);
    }

    public Task<ComponentPrice?> GetLatestByComponentIdAsync(Guid componentId, CancellationToken ct)
    {
        return _context.ComponentPrices
            .Include(p => p.Supplier)
            .Where(p => p.ComponentId == componentId)
            .OrderByDescending(p => p.ValidFrom)
            .ThenByDescending(p => p.CreatedAt)
            .FirstOrDefaultAsync(ct);
    }

    public Task<ComponentPrice?> GetEffectiveAtAsync(Guid componentId, DateOnly asOf, CancellationToken ct)
    {
        // IsActive is intentionally not filtered: a version deactivated by a later one was still the
        // effective price on earlier dates, and historical cost calculations must not shift.
        return _context.ComponentPrices
            .Include(p => p.Supplier)
            .Where(p => p.ComponentId == componentId && p.ValidFrom <= asOf)
            .OrderByDescending(p => p.ValidFrom)
            .ThenByDescending(p => p.CreatedAt)
            .FirstOrDefaultAsync(ct);
    }

    public async Task<IReadOnlyDictionary<Guid, ComponentPrice>> GetEffectiveAtAsync(
        IReadOnlyCollection<Guid> componentIds,
        DateOnly asOf,
        CancellationToken ct)
    {
        if (componentIds.Count == 0)
        {
            return new Dictionary<Guid, ComponentPrice>();
        }

        // One bounded read for the whole composition. The supplier is not joined: pricing uses the
        // unit price and the priced quantity only, and the cost calculation reads this on every
        // keystroke of the composition editor.
        List<Guid> ids = componentIds.Distinct().ToList();

        List<ComponentPrice> candidates = await _context.ComponentPrices
            .AsNoTracking()
            .Where(p => ids.Contains(p.ComponentId) && p.ValidFrom <= asOf)
            .ToListAsync(ct);

        // The same tie-break as the single lookup: the newest ValidFrom wins, and CreatedAt breaks
        // a tie between two versions that start on one day.
        return candidates
            .GroupBy(p => p.ComponentId)
            .ToDictionary(
                group => group.Key,
                group => group
                    .OrderByDescending(p => p.ValidFrom)
                    .ThenByDescending(p => p.CreatedAt)
                    .First());
    }

    public void Add(ComponentPrice price)
    {
        _context.ComponentPrices.Add(price);
    }

    public async Task<int> SaveChangesAsync(CancellationToken ct)
    {
        // Concurrency and unique-constraint violations surface as 409 with a domain code,
        // not as a raw DbUpdateException that middleware can only render as 500.
        return await _context.SaveChangesWithConflictTranslationAsync(ct);
    }
}
