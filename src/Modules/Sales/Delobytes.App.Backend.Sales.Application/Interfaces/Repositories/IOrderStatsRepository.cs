using Delobytes.App.Backend.Sales.Application.Models;

namespace Delobytes.App.Backend.Sales.Application.Interfaces.Repositories;

/// <summary>
/// Read-only access to aggregated order statistics for reporting. Aggregation happens in the
/// database: the repository returns one row per tenant-local day, never a flat row per order line.
/// </summary>
public interface IOrderStatsRepository
{
    /// <summary>
    /// Returns the surviving order lines of the given UTC window, already filtered by currency and
    /// cancellation, aggregated into one <see cref="OrderDailyTotal"/> per tenant-local calendar
    /// day. The whole aggregation runs in SQL, so the number of returned rows is bounded by the
    /// window length in days, not by the number of order lines.
    /// </summary>
    /// <param name="fromUtc">Inclusive lower bound of the order date window, in UTC.</param>
    /// <param name="toUtcExclusive">Exclusive upper bound of the order date window, in UTC.</param>
    /// <param name="currency">Tenant currency; both the order and the line must match it.</param>
    /// <param name="channelId">Optional channel filter. Null means all channels.</param>
    /// <param name="timeZoneId">IANA tenant time zone id used to resolve the local calendar day.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>One aggregate per day with data in the window. Empty when nothing matches.</returns>
    public Task<IReadOnlyList<OrderDailyTotal>> GetDailyTotalsAsync(
        DateTimeOffset fromUtc,
        DateTimeOffset toUtcExclusive,
        string currency,
        Guid? channelId,
        string timeZoneId,
        CancellationToken cancellationToken);
}
