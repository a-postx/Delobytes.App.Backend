using Delobytes.App.Backend.Billing.Application.Interfaces;
using Delobytes.App.Backend.Billing.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Delobytes.App.Backend.Billing.Infrastructure.Persistence.Repositories;

/// <summary>
/// EF Core repository of tenant invoices.
/// </summary>
public sealed class InvoiceRepository : IInvoiceRepository
{
    private readonly BillingDbContext _context;

    public InvoiceRepository(BillingDbContext context)
    {
        _context = context;
    }

    /// <inheritdoc/>
    public Task<Invoice?> FindByIdAsync(Guid invoiceId, CancellationToken cancellationToken)
    {
        return _context.Invoices
            .Include(invoice => invoice.Plan)
            .FirstOrDefaultAsync(invoice => invoice.Id == invoiceId, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<Invoice?> FindByIdForTenantAsync(
        Guid invoiceId,
        Guid tenantId,
        CancellationToken cancellationToken)
    {
        return _context.Invoices
            .Include(invoice => invoice.Plan)
            .FirstOrDefaultAsync(
                invoice => invoice.Id == invoiceId && invoice.TenantId == tenantId,
                cancellationToken);
    }

    /// <inheritdoc/>
    public Task<Invoice?> FindOpenByTenantAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        return _context.Invoices
            .FirstOrDefaultAsync(
                invoice => invoice.TenantId == tenantId && invoice.Status == InvoiceStatuses.Issued,
                cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<List<Invoice>> GetByTenantAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        return await _context.Invoices
            .Where(invoice => invoice.TenantId == tenantId)
            .OrderByDescending(invoice => invoice.IssuedAt)
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<List<Invoice>> GetAdminListAsync(
        string? status,
        Guid? tenantId,
        CancellationToken cancellationToken)
    {
        IQueryable<Invoice> query = _context.Invoices;

        if (!string.IsNullOrWhiteSpace(status))
        {
            string normalizedStatus = status.Trim();
            query = query.Where(invoice => invoice.Status == normalizedStatus);
        }

        if (tenantId.HasValue)
        {
            Guid tenantFilter = tenantId.Value;
            query = query.Where(invoice => invoice.TenantId == tenantFilter);
        }

        return await query
            .OrderByDescending(invoice => invoice.IssuedAt)
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public void Add(Invoice invoice)
    {
        _context.Invoices.Add(invoice);
    }

    /// <inheritdoc/>
    public Task<int> SaveChangesAsync(CancellationToken cancellationToken)
    {
        return _context.SaveChangesAsync(cancellationToken);
    }
}
