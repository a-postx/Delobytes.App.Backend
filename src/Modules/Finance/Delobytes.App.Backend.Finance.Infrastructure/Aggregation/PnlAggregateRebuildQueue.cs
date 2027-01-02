using System.Threading.Channels;
using Delobytes.App.Backend.Finance.Application.Models;

namespace Delobytes.App.Backend.Finance.Infrastructure.Aggregation;

/// <summary>
/// In-memory queue of aggregate rebuild requests. Repeated events of one tenant are coalesced into
/// disjoint date ranges while the worker is busy, so a burst of imports does not trigger a rebuild
/// per event. A queued task is lost on restart, which matches the no-outbox event semantics.
/// </summary>
public sealed class PnlAggregateRebuildQueue
{
    private readonly object _sync = new();
    private readonly Dictionary<Guid, List<PnlAggregateRebuildRange>> _pending = new();
    private readonly Channel<bool> _signal = Channel.CreateUnbounded<bool>(
        new UnboundedChannelOptions { SingleReader = true });

    /// <summary>
    /// Adds a rebuild range of a tenant, merging it with overlapping pending ranges.
    /// </summary>
    public void Enqueue(Guid tenantId, DateOnly from, DateOnly to)
    {
        if (from > to)
        {
            return;
        }

        lock (_sync)
        {
            if (!_pending.TryGetValue(tenantId, out List<PnlAggregateRebuildRange>? ranges))
            {
                ranges = new List<PnlAggregateRebuildRange>();
                _pending.Add(tenantId, ranges);
            }

            ranges.Add(new PnlAggregateRebuildRange
            {
                TenantId = tenantId,
                From = from,
                To = to,
            });

            ranges.Sort((left, right) => left.From.CompareTo(right.From));

            List<PnlAggregateRebuildRange> merged = new();
            PnlAggregateRebuildRange current = ranges[0];

            for (int index = 1; index < ranges.Count; index++)
            {
                PnlAggregateRebuildRange next = ranges[index];

                if (next.From <= current.To)
                {
                    if (next.To > current.To)
                    {
                        current = new PnlAggregateRebuildRange
                        {
                            TenantId = tenantId,
                            From = current.From,
                            To = next.To,
                        };
                    }
                }
                else
                {
                    merged.Add(current);
                    current = next;
                }
            }

            merged.Add(current);
            _pending[tenantId] = merged;
        }

        _signal.Writer.TryWrite(true);
    }

    /// <summary>
    /// Waits for at least one request and returns every request pending at that moment.
    /// </summary>
    public async Task<IReadOnlyList<PnlAggregateRebuildRange>> DequeueAllAsync(CancellationToken cancellationToken)
    {
        await _signal.Reader.ReadAsync(cancellationToken);

        lock (_sync)
        {
            List<PnlAggregateRebuildRange> snapshot = _pending.Values
                .SelectMany(ranges => ranges)
                .ToList();

            _pending.Clear();

            return snapshot;
        }
    }
}
