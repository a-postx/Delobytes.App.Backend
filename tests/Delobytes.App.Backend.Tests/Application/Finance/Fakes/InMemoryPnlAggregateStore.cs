using Delobytes.App.Backend.Finance.Application.Interfaces;
using Delobytes.App.Backend.Finance.Application.Models;
using Delobytes.App.Backend.Finance.Application.ReadModels;
using Delobytes.App.Backend.Finance.Domain.Entities;

namespace Delobytes.App.Backend.Tests.Application.Finance.Fakes;

internal sealed class InMemoryPnlAggregateStore : IPnlAggregateStore
{
    public List<PnlDailyAggregate> SourceAggregates { get; } = new List<PnlDailyAggregate>();

    public List<PnlDailyTaxBucketData> SourceTaxBuckets { get; } = new List<PnlDailyTaxBucketData>();

    public List<PnlDailyAggregate> StoredAggregates { get; } = new List<PnlDailyAggregate>();

    public List<PnlDailyTaxBucket> StoredTaxBuckets { get; } = new List<PnlDailyTaxBucket>();

    public List<PnlAggregateRebuildRange> MissingTenants { get; } = new List<PnlAggregateRebuildRange>();

    public int ReplaceCalls { get; private set; }

    public DateOnly? LastFrom { get; private set; }

    public DateOnly? LastTo { get; private set; }

    public IReadOnlyList<PnlDailyAggregate> LastAggregates { get; private set; } = Array.Empty<PnlDailyAggregate>();

    public IReadOnlyList<PnlDailyTaxBucket> LastTaxBuckets { get; private set; } = Array.Empty<PnlDailyTaxBucket>();

    public Task<IReadOnlyList<string>> GetCurrenciesAsync(
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<string> result = SourceAggregates
            .Where(row => row.PeriodDate >= from && row.PeriodDate <= to)
            .Select(row => row.Currency)
            .Distinct()
            .OrderBy(currency => currency)
            .ToList();

        return Task.FromResult(result);
    }

    public Task<IReadOnlyList<PnlDailyAggregate>> LoadDailyAggregatesAsync(
        DateOnly from,
        DateOnly to,
        string currency,
        TaxProfileTimeline timeline,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<PnlDailyAggregate> result = SourceAggregates
            .Where(row => row.Currency == currency && row.PeriodDate >= from && row.PeriodDate <= to)
            .ToList();

        return Task.FromResult(result);
    }

    public Task<IReadOnlyList<PnlDailyTaxBucketData>> LoadDailyTaxBucketsAsync(
        DateOnly from,
        DateOnly to,
        TaxProfileTimeline timeline,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<PnlDailyTaxBucketData> result = SourceTaxBuckets
            .Where(row => row.PeriodDate >= from && row.PeriodDate <= to)
            .ToList();

        return Task.FromResult(result);
    }

    public Task ReplaceRangeAsync(
        DateOnly from,
        DateOnly to,
        IReadOnlyList<PnlDailyAggregate> aggregates,
        IReadOnlyList<PnlDailyTaxBucket> taxBuckets,
        CancellationToken cancellationToken)
    {
        ReplaceCalls++;
        LastFrom = from;
        LastTo = to;
        LastAggregates = aggregates.ToList();
        LastTaxBuckets = taxBuckets.ToList();

        StoredAggregates.RemoveAll(row => row.PeriodDate >= from && row.PeriodDate <= to);
        StoredTaxBuckets.RemoveAll(row => row.PeriodDate >= from && row.PeriodDate <= to);
        StoredAggregates.AddRange(aggregates);
        StoredTaxBuckets.AddRange(taxBuckets);

        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<PnlAggregateRebuildRange>> LoadTenantsMissingAggregatesAsync(
        CancellationToken cancellationToken)
    {
        return Task.FromResult<IReadOnlyList<PnlAggregateRebuildRange>>(MissingTenants.ToList());
    }

    public Task<IReadOnlyList<PnlDailyAggregate>> GetDailyAggregatesAsync(
        DateOnly from,
        DateOnly to,
        string currency,
        Guid? channelId,
        CancellationToken cancellationToken)
    {
        IEnumerable<PnlDailyAggregate> query = StoredAggregates.Where(row =>
            row.PeriodDate >= from && row.PeriodDate <= to && row.Currency == currency);

        if (channelId.HasValue)
        {
            query = query.Where(row => row.ChannelId == channelId.Value);
        }

        IReadOnlyList<PnlDailyAggregate> result = query
            .OrderBy(row => row.PeriodDate)
            .ThenBy(row => row.ChannelId)
            .ToList();

        return Task.FromResult(result);
    }

    public Task<IReadOnlyList<PnlDailyTaxBucket>> GetDailyTaxBucketsAsync(
        DateOnly from,
        DateOnly to,
        string currency,
        Guid? channelId,
        CancellationToken cancellationToken)
    {
        IEnumerable<PnlDailyTaxBucket> query = StoredTaxBuckets.Where(row =>
            row.PeriodDate >= from && row.PeriodDate <= to && row.Currency == currency);

        if (channelId.HasValue)
        {
            query = query.Where(row => row.ChannelId == channelId.Value);
        }

        IReadOnlyList<PnlDailyTaxBucket> result = query
            .OrderBy(row => row.PeriodDate)
            .ThenBy(row => row.ChannelId)
            .ToList();

        return Task.FromResult(result);
    }
}
