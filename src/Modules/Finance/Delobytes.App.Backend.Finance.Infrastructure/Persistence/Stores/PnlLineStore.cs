using Delobytes.App.Backend.Finance.Application.Interfaces;
using Delobytes.App.Backend.Finance.Application.Models;
using Delobytes.App.Backend.Finance.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Delobytes.App.Backend.Finance.Infrastructure.Persistence.Stores;

/// <summary>
/// EF Core implementation of <see cref="IPnlLineStore"/>.
/// </summary>
public class PnlLineStore : IPnlLineStore
{
    private readonly FinanceDbContext _context;

    /// <param name="context">Finance database context.</param>
    public PnlLineStore(FinanceDbContext context)
    {
        _context = context;
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<PnlLine>> LoadAsync(
        IReadOnlyCollection<Guid> orderLineIds,
        CancellationToken cancellationToken)
    {
        if (orderLineIds.Count == 0)
        {
            return Array.Empty<PnlLine>();
        }

        List<Guid> ids = orderLineIds.ToList();

        return await _context.PnlLines
            .Where(l => ids.Contains(l.OrderLineId))
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<PnlLineSaleFact>> LoadSaleFactsAsync(
        IReadOnlyCollection<Guid> orderLineIds,
        CancellationToken cancellationToken)
    {
        if (orderLineIds.Count == 0)
        {
            return Array.Empty<PnlLineSaleFact>();
        }

        List<Guid> ids = orderLineIds.ToList();

        return await _context.PnlLines
            .AsNoTracking()
            .Where(l => ids.Contains(l.OrderLineId))
            .Select(l => new PnlLineSaleFact
            {
                OrderLineId = l.OrderLineId,
                SaleDate = l.SaleDate,
                ReturnedQuantity = l.ReturnedQuantity,
            })
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public void Add(PnlLine line)
    {
        _context.PnlLines.Add(line);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<Guid>> LoadOrderLineIdsAsync(
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken)
    {
        // The period date is the sale date when the line sold and the first day of its financial
        // period otherwise, so a non-buyout is rebuilt with its period like any other line. Rows
        // with neither date predate the period attribution and would never be selected again: they
        // are included once, so the first backfill repairs them, and excluded afterwards because the
        // recompute writes their dates.
        return await _context.PnlLines
            .AsNoTracking()
            .Where(l =>
                (l.SaleDate == null && l.FinancialPeriodFrom == null)
                || ((l.SaleDate ?? l.FinancialPeriodFrom) >= from
                    && (l.SaleDate ?? l.FinancialPeriodFrom) <= to))
            .Select(l => l.OrderLineId)
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<Guid>> LoadSoldOrderLineIdsAsync(
        Guid? channelId,
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken)
    {
        IQueryable<PnlLine> lines = _context.PnlLines
            .AsNoTracking()
            .Where(l => l.SaleDate != null && l.SaleDate >= from && l.SaleDate <= to);

        if (channelId.HasValue)
        {
            Guid channel = channelId.Value;
            lines = lines.Where(l =>
                _context.OrderLineRefs.Any(r => r.OrderLineId == l.OrderLineId && r.ChannelId == channel));
        }

        return await lines
            .Select(l => l.OrderLineId)
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        return _context.SaveChangesAsync(cancellationToken);
    }
}
