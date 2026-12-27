using Delobytes.App.Backend.Billing.Domain.Entities;

namespace Delobytes.App.Backend.Billing.Application.Interfaces;

/// <summary>
/// Repository of tenant invoices.
/// </summary>
public interface IInvoiceRepository
{
    public Task<Invoice?> FindByIdAsync(Guid invoiceId, CancellationToken cancellationToken);

    public Task<Invoice?> FindByIdForTenantAsync(Guid invoiceId, Guid tenantId, CancellationToken cancellationToken);

    public Task<Invoice?> FindOpenByTenantAsync(Guid tenantId, CancellationToken cancellationToken);

    public Task<List<Invoice>> GetByTenantAsync(Guid tenantId, CancellationToken cancellationToken);

    public Task<List<Invoice>> GetAdminListAsync(
        string? status,
        Guid? tenantId,
        CancellationToken cancellationToken);

    public void Add(Invoice invoice);

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken);
}
