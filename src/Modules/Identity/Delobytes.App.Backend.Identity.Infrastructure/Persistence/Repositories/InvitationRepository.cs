using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Delobytes.App.Backend.Identity.Infrastructure.Persistence.Repositories;

/// <summary>
/// EF Core implementation of IInvitationRepository.
/// </summary>
public class InvitationRepository : IInvitationRepository
{
    private readonly IdentityDbContext _context;
    private readonly TimeProvider _timeProvider;

    public InvitationRepository(IdentityDbContext context, TimeProvider timeProvider)
    {
        _context = context;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Bypasses the tenant query filter deliberately: the accepting user is, by design,
    /// not yet a member of the invitation's target tenant (that is the entire point of
    /// accepting an invite). Authorization here comes from the token being secret and
    /// from the caller's email matching <see cref="Invitation.Email"/> — both checked in
    /// AcceptInvitationCommandHandler — not from tenant membership.
    /// </remarks>
    public Task<Invitation?> FindByTokenAsync(string token, CancellationToken cancellationToken)
        => _context.Invitations
            .IgnoreQueryFilters()
            .Include(i => i.Tenant)
            .FirstOrDefaultAsync(i => i.Token == token, cancellationToken);

    /// <inheritdoc/>
    public Task<Invitation?> FindByIdAsync(Guid invitationId, CancellationToken cancellationToken)
        => _context.Invitations
            .FirstOrDefaultAsync(i => i.Id == invitationId, cancellationToken);

    /// <inheritdoc/>
    public Task<Invitation?> FindPendingByTenantAndEmailAsync(Guid tenantId, string email, CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        return _context.Invitations
            .FirstOrDefaultAsync(
                i => i.TenantId == tenantId &&
                     i.Email == email &&
                     !i.IsAccepted &&
                     i.ExpiresAt > now,
                cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<Invitation>> GetPendingByTenantAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        return await _context.Invitations
            .Where(i => i.TenantId == tenantId && !i.IsAccepted && i.ExpiresAt > now)
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public Task<int> CountPendingByTenantAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        return _context.Invitations
            .CountAsync(
                i => i.TenantId == tenantId && !i.IsAccepted && i.ExpiresAt > now,
                cancellationToken);
    }

    /// <inheritdoc/>
    public void Add(Invitation invitation)
        => _context.Invitations.Add(invitation);

    /// <inheritdoc/>
    public void Remove(Invitation invitation)
        => _context.Invitations.Remove(invitation);

    /// <inheritdoc/>
    public Task<int> SaveChangesAsync(CancellationToken cancellationToken)
        => _context.SaveChangesAsync(cancellationToken);
}
