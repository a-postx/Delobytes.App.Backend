using Delobytes.App.Backend.Catalog.Application.Options;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Domain.Enums;
using Delobytes.App.Backend.Catalog.Infrastructure.Persistence;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Contracts.Storage;
using Delobytes.App.Backend.Contracts.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Delobytes.App.Backend.Catalog.Infrastructure.BackgroundServices;

/// <summary>
/// Ticks on a fixed interval and deletes every photo row that has stayed in
/// <see cref="ProductPhotoStatus.Removed"/> longer than
/// <see cref="ProductPhotoRetentionOptions.RetentionDays"/>, along with its blob.
/// </summary>
public class ProductPhotoGarbageCollector : BackgroundService
{
    private const int DefaultRetentionDays = 30;
    private const int DefaultIntervalHours = 24;
    private const int CleanupBatchSize = 500;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ProductPhotoRetentionOptions _options;
    private readonly ILogger<ProductPhotoGarbageCollector> _logger;
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="ProductPhotoGarbageCollector"/> class.
    /// </summary>
    /// <param name="scopeFactory">Factory for the per-tenant scope that owns the DbContext.</param>
    /// <param name="options">Retention policy.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="timeProvider">Clock used to derive the retention cutoff.</param>
    public ProductPhotoGarbageCollector(
        IServiceScopeFactory scopeFactory,
        IOptions<ProductPhotoRetentionOptions> options,
        ILogger<ProductPhotoGarbageCollector> logger,
        TimeProvider timeProvider)
    {
        _scopeFactory = scopeFactory;
        _options = options.Value;
        _logger = logger;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using PeriodicTimer timer = new PeriodicTimer(GetInterval());

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                ProductPhotoGcResult result = await CleanupAsync(_timeProvider.GetUtcNow(), stoppingToken);

                _logger.LogInformation(
                    "ProductPhotoGarbageCollector: deleted {DeletedPhotos} photo row(s) and {DeletedBlobs} blob(s); {FailedTenants} tenant(s) failed.",
                    result.DeletedPhotos,
                    result.DeletedBlobs,
                    result.FailedTenants);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "ProductPhotoGarbageCollector: tick failed.");
            }
        }
    }

    /// <summary>
    /// Deletes every expired <c>Removed</c> photo row, and the blobs that has no live row references.
    /// </summary>
    /// <param name="now">Current time; the retention cutoff is derived from it.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Per-run counters.</returns>
    public async Task<ProductPhotoGcResult> CleanupAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        ProductPhotoGcResult result = new ProductPhotoGcResult();
        DateTimeOffset threshold = now.AddDays(-GetRetentionDays());
        Guid? cursor = null;

        while (true)
        {
            List<Guid> tenantIds = await GetTenantPageAsync(cursor, cancellationToken);

            foreach (Guid tenantId in tenantIds)
            {
                try
                {
                    (int deletedPhotos, int deletedBlobs) = await CleanupTenantAsync(tenantId, threshold, cancellationToken);

                    result.DeletedPhotos += deletedPhotos;
                    result.DeletedBlobs += deletedBlobs;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    result.FailedTenants++;

                    // The failed tenant's scope is disposed with its dirty change tracker, so nothing
                    // of it can leak into the remaining tenants; its rows are retried on the next tick.
                    _logger.LogError(
                        ex,
                        "ProductPhotoGarbageCollector: cleanup failed for TenantId {TenantId}; its rows are retried on the next tick.",
                        tenantId);
                }
            }

            if (tenantIds.Count < _options.TenantPageSize)
            {
                break;
            }

            cursor = tenantIds[tenantIds.Count - 1];
        }

        return result;
    }

    private async Task<List<Guid>> GetTenantPageAsync(Guid? cursor, CancellationToken cancellationToken)
    {
        // Scope живёт одну страницу: держать DbContext Identity весь многочасовой обход не нужно.
        using IServiceScope lookupScope = _scopeFactory.CreateScope();

        ITenantDirectory tenantDirectory = lookupScope.ServiceProvider.GetRequiredService<ITenantDirectory>();

        return await tenantDirectory.GetActiveTenantIdsAsync(cursor, _options.TenantPageSize, cancellationToken);
    }

    private async Task<(int DeletedPhotos, int DeletedBlobs)> CleanupTenantAsync(
        Guid tenantId,
        DateTimeOffset threshold,
        CancellationToken cancellationToken)
    {
        using IServiceScope scope = _scopeFactory.CreateScope();

        ITenantContextSetter tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContextSetter>();
        tenantContext.SetTenantId(tenantId);

        try
        {
            CatalogDbContext context = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
            IObjectStorage objectStorage = scope.ServiceProvider.GetRequiredService<IObjectStorage>();
            HashSet<string> deletedBlobKeys = new HashSet<string>(StringComparer.Ordinal);

            (int canonicalPhotos, int canonicalBlobs) = await SweepExpiredRowsAsync<ProductPhoto>(
                context,
                objectStorage,
                threshold,
                deletedBlobKeys,
                cancellationToken);

            (int channelPhotos, int channelBlobs) = await SweepExpiredRowsAsync<ChannelProductPhoto>(
                context,
                objectStorage,
                threshold,
                deletedBlobKeys,
                cancellationToken);

            int deletedPhotos = canonicalPhotos + channelPhotos;
            int deletedBlobs = canonicalBlobs + channelBlobs;

            if (deletedPhotos > 0 || deletedBlobs > 0)
            {
                _logger.LogDebug(
                    "ProductPhotoGarbageCollector: TenantId {TenantId}: {DeletedPhotos} row(s) deleted, {DeletedBlobs} blob(s) deleted.",
                    tenantId,
                    deletedPhotos,
                    deletedBlobs);
            }

            return (deletedPhotos, deletedBlobs);
        }
        finally
        {
            tenantContext.Clear();
        }
    }

    private async Task<(int DeletedPhotos, int DeletedBlobs)> SweepExpiredRowsAsync<TPhoto>(
        CatalogDbContext context,
        IObjectStorage objectStorage,
        DateTimeOffset threshold,
        HashSet<string> deletedBlobKeys,
        CancellationToken cancellationToken)
        where TPhoto : class, IPhotoRow
    {
        DbSet<TPhoto> rows = context.Set<TPhoto>();
        int deletedPhotos = 0;
        int deletedBlobs = 0;

        while (true)
        {
            List<ExpiredPhotoRow> batch = await rows
                .AsNoTracking()
                .Where(p => p.Status == ProductPhotoStatus.Removed
                            && p.RemovedAt != null
                            && p.RemovedAt < threshold)
                .OrderBy(p => p.Id)
                .Select(p => new ExpiredPhotoRow(p.Id, p.StorageKey))
                .Take(CleanupBatchSize)
                .ToListAsync(cancellationToken);

            if (batch.Count == 0)
            {
                break;
            }

            // Blobs are content-addressed and shared by both tables, so the candidate set and the
            // liveness check must span both of them.
            HashSet<string> candidateKeys = batch
                .Select(p => p.StorageKey)
                .Where(k => !string.IsNullOrEmpty(k))
                .ToHashSet(StringComparer.Ordinal);

            HashSet<string> liveKeys = await GetLiveKeysAsync(context, candidateKeys, cancellationToken);

            // Identical bytes on two channels of one product resolve to one key, so a key may only go
            // when no live row still points at it; deleting on the first Removed row would blank a live photo.
            List<string> deletableKeys = candidateKeys
                .Where(k => !liveKeys.Contains(k) && !deletedBlobKeys.Contains(k))
                .ToList();

            if (deletableKeys.Count > 0)
            {
                await objectStorage.DeleteManyAsync(StorageArea.ProductPhotos, deletableKeys, cancellationToken);

                foreach (string key in deletableKeys)
                {
                    deletedBlobKeys.Add(key);
                }

                deletedBlobs += deletableKeys.Count;
            }

            List<Guid> ids = batch.Select(p => p.Id).ToList();
            deletedPhotos += await rows
                .Where(p => ids.Contains(p.Id))
                .ExecuteDeleteAsync(cancellationToken);
        }

        return (deletedPhotos, deletedBlobs);
    }

    // Keys are content-addressed, so two rows of one tenant share a key exactly when they share
    // bytes; the (TenantId, ProductId, ContentHash) index backs this lookup. The tenant filter is
    // what scopes the check here, no filter bypass is needed.
    private static async Task<HashSet<string>> GetLiveKeysAsync(
        CatalogDbContext context,
        HashSet<string> candidateKeys,
        CancellationToken cancellationToken)
    {
        if (candidateKeys.Count == 0)
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }

        List<string> liveCanonicalKeys = await context.ProductPhotos
            .Where(p => p.Status != ProductPhotoStatus.Removed
                        && candidateKeys.Contains(p.StorageKey))
            .Select(p => p.StorageKey)
            .ToListAsync(cancellationToken);

        List<string> liveChannelKeys = await context.ChannelProductPhotos
            .Where(p => p.Status != ProductPhotoStatus.Removed
                        && candidateKeys.Contains(p.StorageKey))
            .Select(p => p.StorageKey)
            .ToListAsync(cancellationToken);

        return liveCanonicalKeys
            .Concat(liveChannelKeys)
            .ToHashSet(StringComparer.Ordinal);
    }

    // PeriodicTimer rejects a non-positive period, and a misconfigured interval must not take the
    // whole host down at startup: fall back to the documented default instead.
    private readonly record struct ExpiredPhotoRow(Guid Id, string StorageKey);

    private TimeSpan GetInterval()
    {
        if (_options.IntervalHours <= 0)
        {
            _logger.LogWarning(
                "ProductPhotoGarbageCollector: invalid interval {IntervalHours} hour(s), falling back to {DefaultIntervalHours}.",
                _options.IntervalHours,
                DefaultIntervalHours);

            return TimeSpan.FromHours(DefaultIntervalHours);
        }

        return TimeSpan.FromHours(_options.IntervalHours);
    }

    private int GetRetentionDays()
    {
        if (_options.RetentionDays <= 0)
        {
            _logger.LogWarning(
                "ProductPhotoGarbageCollector: invalid retention {RetentionDays} day(s), falling back to {DefaultRetentionDays}.",
                _options.RetentionDays,
                DefaultRetentionDays);

            return DefaultRetentionDays;
        }

        return _options.RetentionDays;
    }
}
