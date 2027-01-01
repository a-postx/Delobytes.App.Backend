using Delobytes.App.Backend.Finance.Application.Interfaces;
using Delobytes.App.Backend.Finance.Application.Models;
using Delobytes.App.Backend.Finance.Application.ReadModels;
using Delobytes.App.Backend.Finance.Domain.Entities;
using Delobytes.App.Backend.Finance.Domain.Enums;

namespace Delobytes.App.Backend.Tests.Application.Finance.Fakes;

internal sealed class InMemoryPnlJournalStore : IPnlJournalStore
{
    public List<PnlEntry> Entries { get; } = new List<PnlEntry>();

    public Task<IReadOnlyList<PnlEntry>> LoadByIdentityAsync(
        IReadOnlyCollection<JournalIdentityKey> keys,
        CancellationToken cancellationToken)
    {
        HashSet<JournalIdentityKey> lookup = keys.ToHashSet();

        IReadOnlyList<PnlEntry> result = Entries
            .Where(e => lookup.Contains(IdentityKeyOf(e)))
            .ToList();

        return Task.FromResult(result);
    }

    public Task<IReadOnlyList<PnlEntry>> LoadCurrentByComparisonAsync(
        IReadOnlyCollection<JournalComparisonKey> keys,
        CancellationToken cancellationToken)
    {
        HashSet<JournalComparisonKey> lookup = keys.ToHashSet();

        IReadOnlyList<PnlEntry> result = Entries
            .Where(e => e.SupersededByEntryId == null && lookup.Contains(ComparisonKeyOf(e)))
            .ToList();

        return Task.FromResult(result);
    }

    public Task<IReadOnlyList<PnlEntry>> LoadCurrentByAttributionAsync(
        IReadOnlyCollection<OrderLineAttributionKey> keys,
        CancellationToken cancellationToken)
    {
        HashSet<OrderLineAttributionKey> lineKeys = keys.Where(k => k.ExternalLineId != null).ToHashSet();
        HashSet<OrderLineAttributionKey> orderKeys = keys.Where(k => k.ExternalLineId == null).ToHashSet();

        IReadOnlyList<PnlEntry> result = Entries
            .Where(e => e.SupersededByEntryId == null)
            .Where(e =>
                (e.ExternalLineId != null
                    && lineKeys.Contains(OrderLineAttributionKey.ForLine(e.ChannelId, e.ExternalLineId)))
                || (e.ExternalOrderId != null
                    && orderKeys.Contains(OrderLineAttributionKey.ForOrder(e.ChannelId, e.ExternalOrderId, e.ExternalProductId))))
            .ToList();

        return Task.FromResult(result);
    }

    public Task<IReadOnlyCollection<string>> LoadInstanceKeysAsync(
        Guid channelId,
        PnlSource source,
        string reportId,
        CancellationToken cancellationToken)
    {
        string prefix = reportId + ":";

        IReadOnlyCollection<string> result = Entries
            .Where(e =>
                e.ChannelId == channelId
                && e.Source == source
                && e.ReportInstanceKey.StartsWith(prefix, StringComparison.Ordinal))
            .Select(e => e.ReportInstanceKey)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        return Task.FromResult(result);
    }

    public Task AppendAsync(IReadOnlyCollection<PnlEntry> entries, CancellationToken cancellationToken)
    {
        Entries.AddRange(entries);
        return Task.CompletedTask;
    }

    public Task SupersedeAsync(
        IReadOnlyCollection<SupersedeInstruction> instructions,
        CancellationToken cancellationToken)
    {
        foreach (SupersedeInstruction instruction in instructions)
        {
            PnlEntry? entry = Entries.FirstOrDefault(e => e.Id == instruction.SupersededEntryId);

            if (entry != null)
            {
                entry.SupersededByEntryId = instruction.SupersedingEntryId;
                entry.SupersededAt = instruction.SupersededAt;
            }
        }

        return Task.CompletedTask;
    }

    private static JournalIdentityKey IdentityKeyOf(PnlEntry entry)
    {
        return new JournalIdentityKey(
            entry.ChannelId,
            entry.Source,
            entry.ReportInstanceKey,
            entry.ExternalEntryId,
            entry.ExternalProductId,
            entry.Kind,
            entry.Type);
    }

    private static JournalComparisonKey ComparisonKeyOf(PnlEntry entry)
    {
        return new JournalComparisonKey(
            entry.Source,
            entry.ExternalEntryId,
            entry.ExternalProductId,
            entry.Kind,
            entry.Type);
    }
}

internal sealed class InMemoryOrderLineRefStore : IOrderLineRefStore
{
    public Dictionary<Guid, OrderLineRef> Refs { get; } = new Dictionary<Guid, OrderLineRef>();

    public int LoadCalls { get; private set; }

    public Task<IReadOnlyList<OrderLineRef>> LoadAsync(
        IReadOnlyCollection<Guid> orderLineIds,
        CancellationToken cancellationToken)
    {
        LoadCalls++;

        IReadOnlyList<OrderLineRef> result = Refs.Values
            .Where(r => orderLineIds.Contains(r.OrderLineId))
            .ToList();

        return Task.FromResult(result);
    }

    public Task<IReadOnlyList<OrderLineRef>> LoadByAttributionAsync(
        IReadOnlyCollection<OrderLineAttributionKey> keys,
        CancellationToken cancellationToken)
    {
        HashSet<OrderLineAttributionKey> lineKeys = keys.Where(k => k.ExternalLineId != null).ToHashSet();
        HashSet<OrderLineAttributionKey> orderKeys = keys.Where(k => k.ExternalLineId == null).ToHashSet();

        IReadOnlyList<OrderLineRef> result = Refs.Values
            .Where(r =>
                (!string.IsNullOrEmpty(r.ExternalLineId)
                    && lineKeys.Contains(OrderLineAttributionKey.ForLine(r.ChannelId, r.ExternalLineId)))
                || orderKeys.Contains(OrderLineAttributionKey.ForOrder(r.ChannelId, r.ExternalOrderId, r.ExternalProductId)))
            .ToList();

        return Task.FromResult(result);
    }

    public Task UpsertAsync(IReadOnlyCollection<OrderLineRef> refs, CancellationToken cancellationToken)
    {
        foreach (OrderLineRef orderLineRef in refs)
        {
            Refs[orderLineRef.OrderLineId] = orderLineRef;
        }

        return Task.CompletedTask;
    }
}

internal sealed class InMemoryOrderLineCostStore : IOrderLineCostStore
{
    public Dictionary<Guid, OrderLineCost> Costs { get; } = new Dictionary<Guid, OrderLineCost>();

    public int UpsertCalls { get; private set; }

    public Task<IReadOnlyList<OrderLineCost>> LoadAsync(
        IReadOnlyCollection<Guid> orderLineIds,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<OrderLineCost> result = Costs.Values
            .Where(c => orderLineIds.Contains(c.OrderLineId))
            .ToList();

        return Task.FromResult(result);
    }

    public Task<IReadOnlyList<Guid>> UpsertNewerAsync(
        IReadOnlyCollection<OrderLineCost> costs,
        CancellationToken cancellationToken)
    {
        UpsertCalls++;

        List<Guid> accepted = new();

        foreach (OrderLineCost cost in costs
                     .GroupBy(c => c.OrderLineId)
                     .Select(group => group.OrderByDescending(c => c.ResolvedAt).First()))
        {
            if (Costs.TryGetValue(cost.OrderLineId, out OrderLineCost? existing)
                && existing.ResolvedAt >= cost.ResolvedAt)
            {
                continue;
            }

            Costs[cost.OrderLineId] = cost;
            accepted.Add(cost.OrderLineId);
        }

        return Task.FromResult<IReadOnlyList<Guid>>(accepted);
    }
}

internal sealed class InMemoryPnlLineStore : IPnlLineStore
{
    public Dictionary<Guid, PnlLine> Lines { get; } = new Dictionary<Guid, PnlLine>();

    public Task<IReadOnlyList<PnlLine>> LoadAsync(
        IReadOnlyCollection<Guid> orderLineIds,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<PnlLine> result = Lines.Values
            .Where(l => orderLineIds.Contains(l.OrderLineId))
            .ToList();

        return Task.FromResult(result);
    }

    public Task<IReadOnlyList<PnlLineSaleFact>> LoadSaleFactsAsync(
        IReadOnlyCollection<Guid> orderLineIds,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<PnlLineSaleFact> result = Lines.Values
            .Where(l => orderLineIds.Contains(l.OrderLineId))
            .Select(l => new PnlLineSaleFact
            {
                OrderLineId = l.OrderLineId,
                SaleDate = l.SaleDate,
                ReturnedQuantity = l.ReturnedQuantity,
            })
            .ToList();

        return Task.FromResult(result);
    }

    public void Add(PnlLine line)
    {
        Lines[line.OrderLineId] = line;
    }

    public Task<IReadOnlyList<Guid>> LoadOrderLineIdsAsync(
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<Guid> result = Lines.Values
            .Where(l =>
                (l.SaleDate == null && l.FinancialPeriodFrom == null)
                || ((l.SaleDate ?? l.FinancialPeriodFrom) >= from
                    && (l.SaleDate ?? l.FinancialPeriodFrom) <= to))
            .Select(l => l.OrderLineId)
            .ToList();

        return Task.FromResult(result);
    }

    public Task<IReadOnlyList<Guid>> LoadSoldOrderLineIdsAsync(
        Guid? channelId,
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<Guid> result = Lines.Values
            .Where(l => l.SaleDate.HasValue && l.SaleDate >= from && l.SaleDate <= to)
            .Select(l => l.OrderLineId)
            .ToList();

        return Task.FromResult(result);
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }
}



internal sealed class InMemoryPnlExpectationStore : IPnlExpectationStore
{
    public List<PnlLineExpectation> Expectations { get; } = new List<PnlLineExpectation>();

    /// <summary>Estimates the aging pass may resolve, keyed by order line identifier.</summary>
    public Dictionary<Guid, decimal> Estimates { get; } = new Dictionary<Guid, decimal>();

    public Task<IReadOnlyList<PnlLineExpectation>> LoadByOrderLineIdsAsync(
        IReadOnlyCollection<Guid> orderLineIds,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<PnlLineExpectation> result = Expectations
            .Where(e => orderLineIds.Contains(e.OrderLineId))
            .ToList();

        return Task.FromResult(result);
    }

    public Task<IReadOnlyList<PnlLineExpectation>> LoadDueAsync(
        DateTimeOffset now,
        int take,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<PnlLineExpectation> result = Expectations
            .Where(e => e.State == PnlExpectationState.Expected && e.ExpectedBy <= now)
            .OrderBy(e => e.ExpectedBy)
            .Take(take)
            .ToList();

        return Task.FromResult(result);
    }

    public Task<IReadOnlyDictionary<Guid, decimal>> EstimateLogisticsImpactAsync(
        IReadOnlyCollection<Guid> orderLineIds,
        int lookbackDays,
        DateOnly today,
        CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<Guid, decimal> result = orderLineIds
            .Where(id => Estimates.ContainsKey(id))
            .ToDictionary(id => id, id => Estimates[id]);

        return Task.FromResult(result);
    }

    public Task<PnlExpectationPage> GetPageAsync(
        PnlExpectationFilter filter,
        int take,
        string? afterToken,
        CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }

    public Task<PnlExpectationCloseOutcome> CloseWithExceptionAsync(
        Guid expectationId,
        string reason,
        Guid userId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        PnlLineExpectation? expectation = Expectations.FirstOrDefault(e => e.Id == expectationId);

        if (expectation == null)
        {
            return Task.FromResult(new PnlExpectationCloseOutcome(PnlExpectationCloseStatus.NotFound, null));
        }

        if (expectation.State != PnlExpectationState.Overdue)
        {
            return Task.FromResult(new PnlExpectationCloseOutcome(
                PnlExpectationCloseStatus.WrongState, expectation.OrderLineId));
        }

        expectation.State = PnlExpectationState.ClosedWithException;
        expectation.ClosedAt = now;
        expectation.ClosedByUserId = userId;
        expectation.ClosureReason = reason;
        expectation.UpdatedAt = now;

        return Task.FromResult(new PnlExpectationCloseOutcome(
            PnlExpectationCloseStatus.Applied, expectation.OrderLineId));
    }

    public Task<PnlExpectationCloseOutcome> ReopenAsync(
        Guid expectationId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        PnlLineExpectation? expectation = Expectations.FirstOrDefault(e => e.Id == expectationId);

        if (expectation == null)
        {
            return Task.FromResult(new PnlExpectationCloseOutcome(PnlExpectationCloseStatus.NotFound, null));
        }

        if (expectation.State != PnlExpectationState.ClosedWithException)
        {
            return Task.FromResult(new PnlExpectationCloseOutcome(
                PnlExpectationCloseStatus.WrongState, expectation.OrderLineId));
        }

        expectation.State = PnlExpectationState.Overdue;
        expectation.ClosedAt = null;
        expectation.ClosedByUserId = null;
        expectation.ClosureReason = null;
        expectation.UpdatedAt = now;

        return Task.FromResult(new PnlExpectationCloseOutcome(
            PnlExpectationCloseStatus.Applied, expectation.OrderLineId));
    }

    public void Add(PnlLineExpectation expectation)
    {
        Expectations.Add(expectation);
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<Guid>> LoadTenantIdsWithDueAsync(
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<Guid> result = Expectations
            .Where(e => e.State == PnlExpectationState.Expected && e.ExpectedBy <= now)
            .Select(e => e.OrderLineId)
            .Distinct()
            .ToList();

        return Task.FromResult(result);
    }
}
