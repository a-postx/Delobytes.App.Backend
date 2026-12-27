using System.Security.Cryptography;
using System.Text;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Application.Models;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Delobytes.App.Backend.Integrations.Infrastructure.Persistence.Repositories;

/// <summary>
/// EF Core implementation of IConnectionRepository.
/// </summary>
public class ConnectionRepository : IConnectionRepository
{
    private readonly IntegrationsDbContext _context;

    /// <param name="context">Database context.</param>
    public ConnectionRepository(IntegrationsDbContext context)
    {
        _context = context;
    }

    /// <inheritdoc/>
    public Task<Connection?> FindByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        return _context.Connections.FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<Connection?> FindByIdWithTemplateAsync(Guid id, CancellationToken cancellationToken)
    {
        return _context.Connections
                .Include(c => c.SystemChannelTemplate)
                .FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<Connection?> FindByTemplateAsync(Guid systemChannelTemplateId, CancellationToken cancellationToken)
    {
        return _context.Connections
                .Include(c => c.SystemChannelTemplate)
                .FirstOrDefaultAsync(c => c.SystemChannelTemplateId == systemChannelTemplateId, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<Connection?> FindByChannelIdAsync(Guid channelId, CancellationToken cancellationToken)
    {
        return _context.Connections.FirstOrDefaultAsync(c => c.ChannelId == channelId, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<List<Connection>> GetAllByTenantAsync(CancellationToken ct)
    {
        // Every status: an inactive connection is what makes the card show "Не подключено" instead
        // of "Подключить", so the catalogue needs the paused rows as well. Read-only for both
        // callers (catalogue and sync status), so no change tracking is needed.
        return _context.Connections
                .AsNoTracking()
                .Include(c => c.SystemChannelTemplate)
                .ToListAsync(ct);
    }

    /// <inheritdoc/>
    public Task<int> CountConnectedAsync(CancellationToken cancellationToken)
    {
        return _context.Connections.CountAsync(
            connection => connection.Status != ConnectionStatus.Failed,
            cancellationToken);
    }

    /// <inheritdoc/>
    public async Task LockConnectionQuotaAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        if (!string.Equals(
                _context.Database.ProviderName,
                "Npgsql.EntityFrameworkCore.PostgreSQL",
                StringComparison.Ordinal))
        {
            return;
        }

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"integrations-connection-quota:{tenantId:N}"));
        long lockKey = BitConverter.ToInt64(hash, 0);

        await _context.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock({lockKey})",
            cancellationToken);
    }

    /// <inheritdoc/>
    public Task<List<StaleProvisioningConnection>> GetStaleProvisioningAsync(
        DateTimeOffset updatedBefore,
        CancellationToken ct)
    {
        // Cross-tenant by design: the reconciler republishes each row under its own tenant, so the
        // tenant filter has to be bypassed and the shadow TenantId projected out for the caller.
        return _context.Connections
                .IgnoreQueryFilters()
                .Where(c => c.Status == ConnectionStatus.Provisioning
                    && (c.UpdatedAt ?? c.CreatedAt) < updatedBefore)
                .OrderBy(c => c.UpdatedAt ?? c.CreatedAt)
                .Select(c => new StaleProvisioningConnection
                {
                    TenantId = EF.Property<Guid>(c, "TenantId"),
                    Connection = c,
                    TemplateCode = c.SystemChannelTemplate!.Code,
                })
                .ToListAsync(ct);
    }

    /// <inheritdoc/>
    public void Add(Connection connection)
    {
        _context.Connections.Add(connection);
    }

    /// <inheritdoc/>
    public Task<int> SaveChangesAsync(CancellationToken cancellationToken)
    {
        return _context.SaveChangesAsync(cancellationToken);
    }
}
