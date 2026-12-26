using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Application.Models;
using Delobytes.App.Backend.Identity.Domain;
using Delobytes.App.Backend.Identity.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Delobytes.App.Backend.Identity.Infrastructure.Persistence.Repositories;

/// <summary>
/// EF Core implementation of IUserRepository.
/// </summary>
public class UserRepository : IUserRepository
{
    private readonly IdentityDbContext _context;

    public UserRepository(IdentityDbContext context)
    {
        _context = context;
    }

    /// <inheritdoc/>
    public Task<User?> FindByExternalIdAsync(string externalId, string identityProvider, CancellationToken cancellationToken)
        => _context.Users
            .FirstOrDefaultAsync(
                u => u.ExternalId == externalId && u.IdentityProvider == identityProvider,
                cancellationToken);

    /// <inheritdoc/>
    public Task<User?> FindByEmailAsync(string email, string identityProvider, CancellationToken cancellationToken)
    {
        string normalizedEmail = EmailNormalizer.Normalize(email);

        return _context.Users
            .FirstOrDefaultAsync(
                u => u.NormalizedEmail == normalizedEmail && u.IdentityProvider == identityProvider,
                cancellationToken);
    }

    /// <inheritdoc/>
    public Task<User?> FindByEmailAsync(string email, CancellationToken cancellationToken)
    {
        string normalizedEmail = EmailNormalizer.Normalize(email);

        return _context.Users
            .FirstOrDefaultAsync(u => u.NormalizedEmail == normalizedEmail, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<User?> FindByIdAsync(Guid id, CancellationToken cancellationToken)
        => _context.Users.FirstOrDefaultAsync(u => u.Id == id, cancellationToken);

    /// <inheritdoc/>
    public async Task<UserAuthorizationSnapshot?> FindAuthorizationSnapshotAsync(
        Guid userId,
        Guid? tenantId,
        CancellationToken cancellationToken)
    {
        if (tenantId.HasValue)
        {
            Guid targetTenantId = tenantId.Value;

            var row = await _context.Users
                .Where(u => u.Id == userId)
                .Select(u => new
                {
                    u.IsActive,
                    u.TokensValidAfter,
                    Membership = u.Memberships
                        .Where(m => m.TenantId == targetTenantId && m.IsActive)
                        .Select(m => new
                        {
                            m.Role,
                            TenantIsActive = m.Tenant.IsActive,
                        })
                        .FirstOrDefault(),
                })
                .FirstOrDefaultAsync(cancellationToken);

            if (row is null)
            {
                return null;
            }

            return new UserAuthorizationSnapshot(
                row.IsActive,
                row.TokensValidAfter,
                row.Membership is not null,
                row.Membership?.Role,
                row.Membership?.TenantIsActive ?? false);
        }

        var userRow = await _context.Users
            .Where(u => u.Id == userId)
            .Select(u => new
            {
                u.IsActive,
                u.TokensValidAfter,
            })
            .FirstOrDefaultAsync(cancellationToken);

        return userRow is null
            ? null
            : new UserAuthorizationSnapshot(
                userRow.IsActive,
                userRow.TokensValidAfter,
                false,
                null,
                false);
    }

    /// <inheritdoc/>
    public void Add(User user)
        => _context.Users.Add(user);

    /// <inheritdoc/>
    public Task<int> SaveChangesAsync(CancellationToken cancellationToken)
        => _context.SaveChangesAsync(cancellationToken);
}
