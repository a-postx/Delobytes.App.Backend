using Delobytes.App.Backend.Billing.Application.Interfaces;
using Delobytes.App.Backend.Billing.Domain.Entities;

namespace Delobytes.App.Backend.Billing.Infrastructure.Persistence.Repositories;

/// <summary>
/// Writes billing audit entries through the scoped Billing context.
/// </summary>
public sealed class BillingAuditRepository : IBillingAuditRepository
{
    private readonly BillingDbContext _context;

    public BillingAuditRepository(BillingDbContext context)
    {
        _context = context;
    }

    /// <inheritdoc/>
    public void Add(BillingAuditLog auditLog)
    {
        _context.BillingAuditLogs.Add(auditLog);
    }
}
