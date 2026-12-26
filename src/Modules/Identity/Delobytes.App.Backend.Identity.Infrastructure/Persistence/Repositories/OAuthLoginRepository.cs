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
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (_context.Database.IsRelational())
        {
            int affected = await _context.OAuthAuthorizationStates
                .Where(state => state.StateHash == stateHash && state.ConsumedAt == null && state.ExpiresAt > now)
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

        if (state is null || !state.IsActive(now))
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
}
