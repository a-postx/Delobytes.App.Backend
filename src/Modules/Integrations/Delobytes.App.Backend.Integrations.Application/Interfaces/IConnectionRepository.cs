using Delobytes.App.Backend.Integrations.Application.Models;
using Delobytes.App.Backend.Integrations.Domain.Entities;

namespace Delobytes.App.Backend.Integrations.Application.Interfaces;

/// <summary>
/// Repository interface for Connection aggregate.
/// </summary>
public interface IConnectionRepository
{
    /// <summary>
    /// Finds a connection by primary key.
    /// </summary>
    /// <param name="id">Connection identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Connection entity or null.</returns>
    public Task<Connection?> FindByIdAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Finds a connection by primary key with related SystemChannelTemplate loaded.
    /// </summary>
    /// <param name="id">Connection identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Connection entity with Template or null.</returns>
    public Task<Connection?> FindByIdWithTemplateAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Finds the tenant's connection for a channel template. A channel card equals a marketplace, so
    /// there is at most one such row per tenant.
    /// </summary>
    /// <returns>Connection entity with Template or null.</returns>
    public Task<Connection?> FindByTemplateAsync(Guid systemChannelTemplateId, CancellationToken cancellationToken);

    /// <summary>
    /// Finds the connection that owns the given Catalog.Channel.
    /// </summary>
    /// <param name="channelId">Channel identifier minted by Integrations.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Connection entity or null.</returns>
    public Task<Connection?> FindByChannelIdAsync(Guid channelId, CancellationToken cancellationToken);

    /// <summary>
    /// Returns every connection of the current tenant, regardless of status.
    /// </summary>
    public Task<List<Connection>> GetAllByTenantAsync(CancellationToken ct);

    /// <summary>
    /// Returns the number of connections of the current tenant that count against the plan limit.
    /// </summary>
    public Task<int> CountConnectedAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Acquires the tenant-scoped transaction lock that serializes connection limit checks.
    /// </summary>
    public Task LockConnectionQuotaAsync(Guid tenantId, CancellationToken cancellationToken);

    /// <summary>
    /// Returns connections stuck in <c>Provisioning</c> across all tenants, oldest first.
    /// </summary>
    /// <param name="updatedBefore">Rows whose last update is older than this instant are stale.</param>
    /// <param name="ct">Cancellation token.</param>
    public Task<List<StaleProvisioningConnection>> GetStaleProvisioningAsync(
        DateTimeOffset updatedBefore,
        CancellationToken ct);

    public void Add(Connection connection);

    /// <summary>
    /// Persists all pending changes.
    /// </summary>
    /// <returns>The number of state entries written to the database.</returns>
    public Task<int> SaveChangesAsync(CancellationToken cancellationToken);
}
