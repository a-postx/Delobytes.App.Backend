using System.Security.Cryptography;
using System.Text;
using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Delobytes.App.Backend.Identity.Infrastructure.Persistence.Repositories;

/// <summary>
/// EF Core implementation of ITenantMembershipRepository.
/// </summary>
public class TenantMembershipRepository : ITenantMembershipRepository
{
    private readonly IdentityDbContext _context;

    public TenantMembershipRepository(IdentityDbContext context)
    {
        _context = context;
    }

    /// <inheritdoc/>
    public Task<bool> ExistsForUserAsync(Guid userId, CancellationToken cancellationToken)
        => _context.TenantMemberships
            .AnyAsync(m => m.UserId == userId && m.IsActive, cancellationToken);

    /// <inheritdoc/>
    public Task<int> CountActiveByUserAsync(Guid userId, CancellationToken cancellationToken)
        => _context.TenantMemberships
            .CountAsync(m => m.UserId == userId && m.IsActive, cancellationToken);

    /// <inheritdoc/>
    public Task<int> CountActiveByTenantAsync(Guid tenantId, CancellationToken cancellationToken)
        => _context.TenantMemberships
            .CountAsync(m => m.TenantId == tenantId && m.IsActive, cancellationToken);

    /// <inheritdoc/>
    public async Task LockSeatQuotaAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        if (!string.Equals(
                _context.Database.ProviderName,
                "Npgsql.EntityFrameworkCore.PostgreSQL",
                StringComparison.Ordinal))
        {
            return;
        }

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"identity-seat-quota:{tenantId:N}"));
        long lockKey = BitConverter.ToInt64(hash, 0);

        await _context.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock({lockKey})",
            cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<TenantMembership>> GetActiveByUserAsync(Guid userId, CancellationToken cancellationToken)
        => await _context.TenantMemberships
            .Where(m => m.UserId == userId && m.IsActive && m.Tenant.IsActive)
            .Include(m => m.Tenant)
            .ToListAsync(cancellationToken);

    /// <inheritdoc/>
    public Task<TenantMembership?> FindActiveByUserAndTenantAsync(Guid userId, Guid tenantId, CancellationToken cancellationToken)
        => _context.TenantMemberships
            .FirstOrDefaultAsync(
                m => m.UserId == userId && m.TenantId == tenantId && m.IsActive && m.Tenant.IsActive,
                cancellationToken);

    /// <inheritdoc/>
    public Task<int> CountAdministratorsByTenantAsync(Guid tenantId, CancellationToken cancellationToken)
        => _context.TenantMemberships
            .CountAsync(m => m.TenantId == tenantId && m.IsActive && m.Role == Role.Administrator, cancellationToken);

    /// <inheritdoc/>
    public async Task<IReadOnlyList<TenantMembership>> GetActiveByTenantAsync(Guid tenantId, CancellationToken cancellationToken)
        => await _context.TenantMemberships
            .Where(m => m.TenantId == tenantId && m.IsActive)
            .Include(m => m.User)
            .ToListAsync(cancellationToken);

    /// <inheritdoc/>
    public Task<TenantMembership?> FindByIdAsync(Guid membershipId, CancellationToken cancellationToken)
        => _context.TenantMemberships
            .FirstOrDefaultAsync(m => m.Id == membershipId, cancellationToken);

    /// <inheritdoc/>
    public void Add(TenantMembership membership)
        => _context.TenantMemberships.Add(membership);

    /// <inheritdoc/>
    public void Remove(TenantMembership membership)
        => _context.TenantMemberships.Remove(membership);

    /// <inheritdoc/>
    public Task<int> SaveChangesAsync(CancellationToken cancellationToken)
        => _context.SaveChangesAsync(cancellationToken);
}
