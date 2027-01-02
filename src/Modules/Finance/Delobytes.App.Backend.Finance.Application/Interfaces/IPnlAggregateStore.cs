namespace Delobytes.App.Backend.Finance.Application.Interfaces;

using Delobytes.App.Backend.Finance.Application.Models;
using Delobytes.App.Backend.Finance.Application.ReadModels;
using Delobytes.App.Backend.Finance.Domain.Entities;

/// <summary>
/// Persistence port of the daily P&amp;L aggregates and tax buckets.
/// </summary>
public interface IPnlAggregateStore
{
    /// <summary>
    /// Lists the currencies present in the P&amp;L lines of a date range.
    /// </summary>
    public Task<IReadOnlyList<string>> GetCurrenciesAsync(
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken);

    /// <summary>
    /// Folds the P&amp;L lines of one currency and date range into daily per-channel aggregates.
    /// </summary>
    public Task<IReadOnlyList<PnlDailyAggregate>> LoadDailyAggregatesAsync(
        DateOnly from,
        DateOnly to,
        string currency,
        TaxProfileTimeline timeline,
        CancellationToken cancellationToken);

    /// <summary>
    /// Folds the taxable sale lines of a date range into daily per-channel and per-rate tax buckets.
    /// </summary>
    public Task<IReadOnlyList<PnlDailyTaxBucketData>> LoadDailyTaxBucketsAsync(
        DateOnly from,
        DateOnly to,
        TaxProfileTimeline timeline,
        CancellationToken cancellationToken);

    /// <summary>
    /// Replaces the aggregate and tax bucket rows of the whole date range in a single transaction.
    /// </summary>
    public Task ReplaceRangeAsync(
        DateOnly from,
        DateOnly to,
        IReadOnlyList<PnlDailyAggregate> aggregates,
        IReadOnlyList<PnlDailyTaxBucket> taxBuckets,
        CancellationToken cancellationToken);

    /// <summary>
    /// Lists the tenants that have P&amp;L lines but no aggregate rows yet, with the range to build.
    /// System-level: runs outside a tenant scope to discover the initial backfill targets.
    /// </summary>
    public Task<IReadOnlyList<PnlAggregateRebuildRange>> LoadTenantsMissingAggregatesAsync(
        CancellationToken cancellationToken);

    /// <summary>
    /// Reads daily aggregates of a report currency, optionally narrowed to one channel.
    /// </summary>
    public Task<IReadOnlyList<PnlDailyAggregate>> GetDailyAggregatesAsync(
        DateOnly from,
        DateOnly to,
        string currency,
        Guid? channelId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Reads daily tax buckets of a report currency, optionally narrowed to one channel.
    /// </summary>
    public Task<IReadOnlyList<PnlDailyTaxBucket>> GetDailyTaxBucketsAsync(
        DateOnly from,
        DateOnly to,
        string currency,
        Guid? channelId,
        CancellationToken cancellationToken);
}
