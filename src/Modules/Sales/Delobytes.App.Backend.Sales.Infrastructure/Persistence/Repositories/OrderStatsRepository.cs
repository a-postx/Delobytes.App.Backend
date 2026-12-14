using Delobytes.App.Backend.Sales.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Sales.Application.Models;
using Delobytes.App.Backend.Sales.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Delobytes.App.Backend.Sales.Infrastructure.Persistence.Repositories;

/// <summary>
/// EF Core LINQ implementation of <see cref="IOrderStatsRepository"/>.
/// </summary>
public class OrderStatsRepository : IOrderStatsRepository
{
    private readonly SalesDbContext _context;

    /// <summary>
    /// Initializes a new instance of the <see cref="OrderStatsRepository"/> class.
    /// </summary>
    /// <param name="context">Sales database context.</param>
    public OrderStatsRepository(SalesDbContext context)
    {
        _context = context;
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<OrderDailyTotal>> GetDailyTotalsAsync(
        DateTimeOffset fromUtc,
        DateTimeOffset toUtcExclusive,
        string currency,
        Guid? channelId,
        string timeZoneId,
        CancellationToken cancellationToken)
    {
        return await BuildDailyTotalsQuery(fromUtc, toUtcExclusive, currency, channelId, timeZoneId)
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Builds the grouped query so its SQL translation can be asserted without a database.
    /// </summary>
    /// <param name="fromUtc">Inclusive lower bound of the order date window, in UTC.</param>
    /// <param name="toUtcExclusive">Exclusive upper bound of the order date window, in UTC.</param>
    /// <param name="currency">Tenant currency; both the order and the line must match it.</param>
    /// <param name="channelId">Optional channel filter. Null means all channels.</param>
    /// <param name="timeZoneId">IANA tenant time zone id used to resolve the local calendar day.</param>
    /// <returns>The aggregate query.</returns>
    public IQueryable<OrderDailyTotal> BuildDailyTotalsQuery(
        DateTimeOffset fromUtc,
        DateTimeOffset toUtcExclusive,
        string currency,
        Guid? channelId,
        string timeZoneId)
    {
        // Starts from OrderLines so EF Core emits a single INNER JOIN on the existing FK
        IQueryable<OrderLine> query = _context.OrderLines
            .AsNoTracking()
            .Where(line => !line.IsCancelled
                && line.Currency == currency
                && line.Order.Currency == currency
                && line.Order.OrderDate >= fromUtc
                && line.Order.OrderDate < toUtcExclusive);

        if (channelId.HasValue)
        {
            query = query.Where(line => line.Order.ChannelId == channelId.Value);
        }

        // UtcDateTime is a no-op conversion on a timestamptz column, which lets Npgsql translate
        // ConvertTimeBySystemTimeZoneId into `"OrderDate" AT TIME ZONE @timeZoneId`. The .Date
        // member then becomes date_trunc('day', ...), so the group key is the tenant-local day and
        // the aggregation runs entirely in PostgreSQL.
        return query
            .GroupBy(line => TimeZoneInfo.ConvertTimeBySystemTimeZoneId(
                line.Order.OrderDate.UtcDateTime, timeZoneId).Date)
            .Select(group => new OrderDailyTotal
            {
                Day = DateOnly.FromDateTime(group.Key),
                Quantity = group.Sum(line => line.Quantity),
                Amount = group.Sum(line => (line.UnitPrice ?? 0m) * line.Quantity),
                OrderCount = group.Select(line => line.OrderId).Distinct().Count(),
            });
    }
}
