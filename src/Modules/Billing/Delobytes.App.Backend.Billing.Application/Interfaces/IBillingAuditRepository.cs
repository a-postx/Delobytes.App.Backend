using Delobytes.App.Backend.Billing.Domain.Entities;

namespace Delobytes.App.Backend.Billing.Application.Interfaces;

/// <summary>
/// Writes billing audit entries.
/// </summary>
public interface IBillingAuditRepository
{
    public void Add(BillingAuditLog auditLog);
}
