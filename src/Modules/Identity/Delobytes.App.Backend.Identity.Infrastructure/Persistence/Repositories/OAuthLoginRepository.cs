using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Application.Services;
using Delobytes.App.Backend.Identity.Domain.Entities;
using Delobytes.App.Backend.Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Delobytes.App.Backend.Identity.Infrastructure.Persistence.Repositories;

/// <summary>
/// EF Core implementation of <see cref="IOAuthLoginRepository"/>. Consumption is a conditional
/// update in PostgreSQL, so two concurrent callbacks cannot both redeem the same state or ticket.
/// </summary>
public class OAuthLoginRepository : IOAuthLoginRepository
{
    private const int CleanupBatchSize = 500;

    private readonly IdentityDbContext _context;

    /// <param name="context">Identity database context.</param>
    public OAuthLoginRepository(IdentityDbContext context)
    {
        _context = context;
    }

    /// <inheritdoc/>
    public void AddState(OAuthAuthorizationState state)
    {
        _context.OAuthAuthorizationStates.Add(state);
    }

    /// <inheritdoc/>
    public void AddTicket(OAuthLoginTicket ticket)
    {
        _context.OAuthLoginTickets.Add(ticket);
    }

    /// <inheritdoc/>
    public async Task<OAuthAuthorizationState?> ConsumeStateAsync(
        string stateHash,
        string bindingHash,
        string provider,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (_context.Database.IsRelational())
        {
            int affected = await _context.OAuthAuthorizationStates
                .Where(state => state.StateHash == stateHash
                    && state.BindingHash == bindingHash
                    && state.Provider == provider
                    && state.ConsumedAt == null
                    && state.ExpiresAt > now)
                .ExecuteUpdateAsync(setters => setters.SetProperty(state => state.ConsumedAt, now), cancellationToken);

            if (affected == 0)
            {
                return null;
            }

            return await _context.OAuthAuthorizationStates
                .AsNoTracking()
                .FirstOrDefaultAsync(state => state.StateHash == stateHash, cancellationToken);
        }

        OAuthAuthorizationState? state = await _context.OAuthAuthorizationStates
            .FirstOrDefaultAsync(candidate => candidate.StateHash == stateHash, cancellationToken);

        if (state is null
            || !OAuthPkce.FixedTimeEquals(state.BindingHash, bindingHash)
            || !string.Equals(state.Provider, provider, StringComparison.Ordinal)
            || !state.IsActive(now))
        {
            return null;
        }

        state.Consume(now);
        await _context.SaveChangesAsync(cancellationToken);

        return state;
    }

    /// <inheritdoc/>
    public async Task<OAuthLoginTicket?> ConsumeTicketAsync(
        string ticketHash,
        string bindingHash,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (_context.Database.IsRelational())
        {
            int affected = await _context.OAuthLoginTickets
                .Where(ticket => ticket.TicketHash == ticketHash
                    && ticket.BindingHash == bindingHash
                    && ticket.ConsumedAt == null
                    && ticket.ExpiresAt > now)
                .ExecuteUpdateAsync(setters => setters.SetProperty(ticket => ticket.ConsumedAt, now), cancellationToken);

            if (affected == 0)
            {
                return null;
            }

            return await _context.OAuthLoginTickets
                .AsNoTracking()
                .FirstOrDefaultAsync(ticket => ticket.TicketHash == ticketHash, cancellationToken);
        }

        OAuthLoginTicket? ticket = await _context.OAuthLoginTickets
            .FirstOrDefaultAsync(candidate => candidate.TicketHash == ticketHash, cancellationToken);

        if (ticket is null || !OAuthPkce.FixedTimeEquals(ticket.BindingHash, bindingHash) || !ticket.IsActive(now))
        {
            return null;
        }

        ticket.Consume(now);
        await _context.SaveChangesAsync(cancellationToken);

        return ticket;
    }

    /// <inheritdoc/>
    public Task<int> SaveChangesAsync(CancellationToken cancellationToken)
    {
        return _context.SaveChangesAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<int> DeleteExpiredBeforeAsync(DateTimeOffset threshold, CancellationToken cancellationToken)
    {
        if (_context.Database.IsRelational())
        {
            int deletedStates = await DeleteExpiredStatesAsync(threshold, cancellationToken);
            int deletedTickets = await DeleteExpiredTicketsAsync(threshold, cancellationToken);

            return deletedStates + deletedTickets;
        }

        List<OAuthAuthorizationState> expiredStates = await _context.OAuthAuthorizationStates
            .Where(state => state.ExpiresAt < threshold)
            .ToListAsync(cancellationToken);

        List<OAuthLoginTicket> expiredTickets = await _context.OAuthLoginTickets
            .Where(ticket => ticket.ExpiresAt < threshold)
            .ToListAsync(cancellationToken);

        _context.OAuthAuthorizationStates.RemoveRange(expiredStates);
        _context.OAuthLoginTickets.RemoveRange(expiredTickets);
        await _context.SaveChangesAsync(cancellationToken);

        return expiredStates.Count + expiredTickets.Count;
    }

    // The date filter is evaluated while selecting the batch because EF Core's SQLite provider
    // cannot translate a DateTimeOffset comparison inside ExecuteDeleteAsync; the delete itself
    // then runs server-side by primary key.
    private async Task<int> DeleteExpiredStatesAsync(DateTimeOffset threshold, CancellationToken cancellationToken)
    {
        int deleted = 0;

        while (true)
        {
            List<Guid> ids = await _context.OAuthAuthorizationStates
                .AsNoTracking()
                .Where(state => state.ExpiresAt < threshold)
                .OrderBy(state => state.Id)
                .Select(state => state.Id)
                .Take(CleanupBatchSize)
                .ToListAsync(cancellationToken);

            if (ids.Count == 0)
            {
                break;
            }

            deleted += await _context.OAuthAuthorizationStates
                .Where(state => ids.Contains(state.Id))
                .ExecuteDeleteAsync(cancellationToken);
        }

        return deleted;
    }

    private async Task<int> DeleteExpiredTicketsAsync(DateTimeOffset threshold, CancellationToken cancellationToken)
    {
        int deleted = 0;

        while (true)
        {
            List<Guid> ids = await _context.OAuthLoginTickets
                .AsNoTracking()
                .Where(ticket => ticket.ExpiresAt < threshold)
                .OrderBy(ticket => ticket.Id)
                .Select(ticket => ticket.Id)
                .Take(CleanupBatchSize)
                .ToListAsync(cancellationToken);

            if (ids.Count == 0)
            {
                break;
            }

            deleted += await _context.OAuthLoginTickets
                .Where(ticket => ids.Contains(ticket.Id))
                .ExecuteDeleteAsync(cancellationToken);
        }

        return deleted;
    }
}
