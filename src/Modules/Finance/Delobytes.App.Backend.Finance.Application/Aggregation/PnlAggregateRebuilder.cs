using Delobytes.App.Backend.Contracts.Accounting;
using Delobytes.App.Backend.Finance.Application.Interfaces;
using Delobytes.App.Backend.Finance.Application.Models;
using Delobytes.App.Backend.Finance.Application.Queries;
using Delobytes.App.Backend.Finance.Application.ReadModels;
using Delobytes.App.Backend.Finance.Domain.Entities;
using Microsoft.Extensions.Logging;

namespace Delobytes.App.Backend.Finance.Application.Aggregation;

/// <summary>
/// Rebuilds the daily P&amp;L aggregates and tax buckets of a tenant for an inclusive date range.
/// The range is processed month by month so a long backfill never holds one huge transaction.
/// </summary>
public sealed class PnlAggregateRebuilder
{
    private readonly IPnlAggregateStore _store;
    private readonly ITenantSettingsProvider _settingsProvider;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<PnlAggregateRebuilder> _logger;

    /// <param name="store">Aggregate persistence port.</param>
    /// <param name="settingsProvider">Provider of the tax profile timeline.</param>
    /// <param name="timeProvider">Clock source.</param>
    /// <param name="logger">Logger instance.</param>
    public PnlAggregateRebuilder(
        IPnlAggregateStore store,
        ITenantSettingsProvider settingsProvider,
        TimeProvider timeProvider,
        ILogger<PnlAggregateRebuilder> logger)
    {
        _store = store;
        _settingsProvider = settingsProvider;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>
    /// Rebuilds the daily aggregates and tax buckets of the inclusive range.
    /// </summary>
    public async Task RebuildAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        if (from > to)
        {
            return;
        }

        TaxProfileTimeline timeline = await PnlViewFactory.LoadTimelineAsync(_settingsProvider, cancellationToken);
        DateOnly monthStart = new DateOnly(from.Year, from.Month, 1);

        while (monthStart <= to)
        {
            DateOnly monthEnd = monthStart.AddMonths(1).AddDays(-1);
            DateOnly chunkFrom = monthStart < from ? from : monthStart;
            DateOnly chunkTo = monthEnd > to ? to : monthEnd;

            await RebuildChunkAsync(chunkFrom, chunkTo, timeline, cancellationToken);
            monthStart = monthStart.AddMonths(1);
        }
    }

    private async Task RebuildChunkAsync(
        DateOnly from,
        DateOnly to,
        TaxProfileTimeline timeline,
        CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        List<PnlDailyAggregate> aggregates = new();

        IReadOnlyList<string> currencies = await _store.GetCurrenciesAsync(from, to, cancellationToken);

        foreach (string currency in currencies)
        {
            IReadOnlyList<PnlDailyAggregate> rows = await _store.LoadDailyAggregatesAsync(
                from,
                to,
                currency,
                timeline,
                cancellationToken);

            foreach (PnlDailyAggregate row in rows)
            {
                row.Id = row.Id == Guid.Empty ? Guid.NewGuid() : row.Id;
                row.UpdatedAt = now;
                aggregates.Add(row);
            }
        }

        IReadOnlyList<PnlDailyTaxBucketData> taxData = await _store.LoadDailyTaxBucketsAsync(
            from,
            to,
            timeline,
            cancellationToken);

        List<PnlDailyTaxBucket> taxBuckets = taxData
            .Select(bucket => new PnlDailyTaxBucket
            {
                Id = Guid.NewGuid(),
                ChannelId = bucket.ChannelId ?? Guid.Empty,
                PeriodDate = bucket.PeriodDate,
                Currency = bucket.Currency,
                UsnRatePercent = bucket.UsnRatePercent,
                VatRatePercent = bucket.VatRatePercent,
                Lines = bucket.Lines,
                RevenueAmount = bucket.RevenueAmount,
                VatAmount = bucket.VatAmount,
                UsnAmount = bucket.UsnAmount,
                UpdatedAt = now,
            })
            .ToList();

        await _store.ReplaceRangeAsync(from, to, aggregates, taxBuckets, cancellationToken);

        _logger.LogDebug(
            "Rebuilt P&L daily aggregates. From={From}, To={To}, Aggregates={Aggregates}, TaxBuckets={TaxBuckets}",
            from,
            to,
            aggregates.Count,
            taxBuckets.Count);
    }
}
