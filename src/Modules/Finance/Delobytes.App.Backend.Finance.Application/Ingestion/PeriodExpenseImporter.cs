using Delobytes.App.Backend.Finance.Application.Interfaces;
using Delobytes.App.Backend.Finance.Application.Models;
using Delobytes.App.Backend.Finance.Domain;
using Delobytes.App.Backend.Finance.Domain.Entities;
using Delobytes.App.Backend.Finance.Domain.Enums;
using Delobytes.App.Backend.Integrations.Contracts.Models;
using Microsoft.Extensions.Logging;

namespace Delobytes.App.Backend.Finance.Application.Ingestion;

/// <summary>
/// Imports periodic expenses reported by a channel: resolves the category code, maps the contract
/// to the expense ledger and lets the store drop duplicates and replace superseded report rows.
/// </summary>
public sealed class PeriodExpenseImporter
{
    private readonly IPnlExpenseStore _store;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<PeriodExpenseImporter> _logger;

    /// <param name="store">Periodic expense store.</param>
    /// <param name="timeProvider">Clock source.</param>
    /// <param name="logger">Logger instance.</param>
    public PeriodExpenseImporter(
        IPnlExpenseStore store,
        TimeProvider timeProvider,
        ILogger<PeriodExpenseImporter> logger)
    {
        _store = store;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>
    /// Imports one batch of periodic expenses of a channel.
    /// </summary>
    /// <param name="channelId">Channel the expenses belong to.</param>
    /// <param name="snapshots">Contract snapshots of the batch.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Counters of the imported batch.</returns>
    public async Task<PnlExpenseImportResult> ProcessAsync(
        Guid channelId,
        IReadOnlyList<ChannelPeriodExpenseSnapshot> snapshots,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(snapshots);

        if (snapshots.Count == 0)
        {
            return new PnlExpenseImportResult(0, 0, 0, 0, 0);
        }

        IReadOnlyList<PnlExpenseCategory> categories = await _store.GetCategoriesAsync(
            ensureSystemDefaults: false,
            cancellationToken);

        if (NeedsSystemDefaults(categories, snapshots))
        {
            categories = await _store.GetCategoriesAsync(
                ensureSystemDefaults: true,
                cancellationToken);
        }

        Dictionary<string, PnlExpenseCategory> categoriesByCode = categories
            .ToDictionary(category => category.Code, StringComparer.Ordinal);

        List<PnlExpenseEntry> entries = new();
        int failed = 0;

        foreach (ChannelPeriodExpenseSnapshot snapshot in snapshots)
        {
            try
            {
                entries.Add(Map(snapshot, channelId, categoriesByCode));
            }
            catch (Exception ex)
            {
                failed++;

                _logger.LogError(
                    ex,
                    "Failed to map period expense ExternalEntryId={ExternalEntryId}, CategoryCode={CategoryCode}",
                    snapshot.ExternalEntryId,
                    snapshot.CategoryCode);
            }
        }

        if (entries.Count == 0)
        {
            return new PnlExpenseImportResult(0, 0, 0, 0, failed);
        }

        PnlExpenseImportResult result = await _store.ImportEntriesAsync(entries, cancellationToken);

        return new PnlExpenseImportResult(
            result.Appended,
            result.Duplicates,
            result.Superseded,
            result.Updated,
            result.Failed + failed);
    }

    private static bool NeedsSystemDefaults(
        IReadOnlyList<PnlExpenseCategory> categories,
        IReadOnlyList<ChannelPeriodExpenseSnapshot> snapshots)
    {
        HashSet<string> existingCodes = categories
            .Select(category => category.Code)
            .ToHashSet(StringComparer.Ordinal);

        return PnlExpenseDefaults.Categories.Any(seed =>
            !existingCodes.Contains(seed.Code)
            && snapshots.Any(snapshot => string.Equals(snapshot.CategoryCode, seed.Code, StringComparison.Ordinal)));
    }

    private PnlExpenseEntry Map(
        ChannelPeriodExpenseSnapshot snapshot,
        Guid channelId,
        IReadOnlyDictionary<string, PnlExpenseCategory> categoriesByCode)
    {
        if (snapshot.Amount < 0m)
        {
            throw new InvalidOperationException(
                $"Period expense {snapshot.ExternalEntryId} carries a negative amount {snapshot.Amount}; the sign belongs in Direction.");
        }

        if (string.IsNullOrWhiteSpace(snapshot.ExternalEntryId)
            || string.IsNullOrWhiteSpace(snapshot.ReportInstanceKey))
        {
            throw new InvalidOperationException("Period expense carries no external identity.");
        }

        if (snapshot.PeriodFrom > snapshot.PeriodTo)
        {
            throw new InvalidOperationException(
                $"Period expense {snapshot.ExternalEntryId} has PeriodFrom later than PeriodTo.");
        }

        if (!categoriesByCode.TryGetValue(snapshot.CategoryCode ?? string.Empty, out PnlExpenseCategory? category))
        {
            throw new InvalidOperationException(
                $"Period expense {snapshot.ExternalEntryId} references unknown category code '{snapshot.CategoryCode}'.");
        }

        return new PnlExpenseEntry
        {
            Id = Guid.NewGuid(),
            CategoryId = category.Id,
            ChannelId = channelId,
            Amount = snapshot.Amount,
            Direction = MapDirection(snapshot.Direction),
            Currency = string.IsNullOrWhiteSpace(snapshot.Currency) ? "RUB" : snapshot.Currency,
            DocumentDate = snapshot.DocumentDate,
            PeriodFrom = snapshot.PeriodFrom,
            PeriodTo = snapshot.PeriodTo,
            Source = MapSource(snapshot.Source),
            ExternalEntryId = snapshot.ExternalEntryId,
            ReportInstanceKey = snapshot.ReportInstanceKey,
            UnitNumber = string.IsNullOrWhiteSpace(snapshot.UnitNumber) ? null : snapshot.UnitNumber,
            CreatedAt = _timeProvider.GetUtcNow(),
        };
    }

    private static PnlExpenseSource MapSource(FinanceEntrySource source)
    {
        return source switch
        {
            FinanceEntrySource.WbReport => PnlExpenseSource.WbReport,
            FinanceEntrySource.OzonAccrual => PnlExpenseSource.OzonAccrual,
            _ => throw new ArgumentOutOfRangeException(nameof(source), source, "Unmapped period expense source."),
        };
    }

    private static PnlEntryDirection MapDirection(FinanceEntryDirection direction)
    {
        return direction switch
        {
            FinanceEntryDirection.Income => PnlEntryDirection.Income,
            FinanceEntryDirection.Expense => PnlEntryDirection.Expense,
            _ => throw new ArgumentOutOfRangeException(nameof(direction), direction, "Unmapped period expense direction."),
        };
    }
}
