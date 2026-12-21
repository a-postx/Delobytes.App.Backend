using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Delobytes.App.Backend.Catalog.Infrastructure.Persistence.Repositories;

/// <summary>
/// EF Core implementation of <see cref="IChannelProductRepository"/>.
/// </summary>
public class ChannelProductRepository : IChannelProductRepository
{
    private readonly CatalogDbContext _context;

    /// <summary>
    /// Initializes a new instance of the <see cref="ChannelProductRepository"/> class.
    /// </summary>
    /// <param name="context">Catalog database context.</param>
    public ChannelProductRepository(CatalogDbContext context)
    {
        _context = context;
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<ChannelProduct>> GetAbandonedLinksAsync(
        Guid channelId,
        DateTimeOffset syncedBefore,
        CancellationToken cancellationToken)
    {
        // Links the run never touched keep a stamp from an earlier run, or none at all when they were
        // created outside any import. Only the former is evidence of absence: a link with no stamp
        // has never been seen by an import, so no run can claim to have missed it.
        return await _context.ChannelProducts
            .Where(cp => cp.ChannelId == channelId
                && cp.IsActive
                && cp.LastSyncedAt != null
                && cp.LastSyncedAt < syncedBefore)
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        return _context.SaveChangesAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyDictionary<string, ChannelProduct>> GetByExternalIdsAsync(
        Guid channelId,
        IReadOnlyCollection<string> externalProductIds,
        CancellationToken cancellationToken)
    {
        if (externalProductIds.Count == 0)
        {
            return new Dictionary<string, ChannelProduct>(StringComparer.Ordinal);
        }

        List<string> ids = externalProductIds.Distinct(StringComparer.Ordinal).ToList();

        List<ChannelProduct> links = await _context.ChannelProducts
            .Where(cp => cp.ChannelId == channelId && ids.Contains(cp.ExternalProductId))
            .ToListAsync(cancellationToken);

        return links.ToDictionary(link => link.ExternalProductId, StringComparer.Ordinal);
    }

    /// <inheritdoc/>
    public Task<Guid?> FindProductIdAsync(
        Guid channelId,
        string externalProductId,
        CancellationToken cancellationToken)
    {
        // The natural key is unique, so at most one row matches.
        return _context.ChannelProducts
            .AsNoTracking()
            .Where(cp => cp.ChannelId == channelId && cp.ExternalProductId == externalProductId)
            .Select(cp => (Guid?)cp.ProductId)
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyDictionary<Guid, Guid>> GetProductIdsByChannelProductIdsAsync(
        IReadOnlyCollection<Guid> channelProductIds,
        CancellationToken cancellationToken)
    {
        if (channelProductIds.Count == 0)
        {
            return new Dictionary<Guid, Guid>();
        }

        List<Guid> ids = channelProductIds.Distinct().ToList();

        List<KeyValuePair<Guid, Guid>> pairs = await _context.ChannelProducts
            .AsNoTracking()
            .Where(cp => ids.Contains(cp.Id))
            .Select(cp => new KeyValuePair<Guid, Guid>(cp.Id, cp.ProductId))
            .ToListAsync(cancellationToken);

        return pairs.ToDictionary(pair => pair.Key, pair => pair.Value);
    }
}
