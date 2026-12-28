using Delobytes.App.Backend.Billing.Domain;
using Delobytes.App.Backend.Billing.Domain.Entities;
using Delobytes.App.Backend.Contracts.Tenancy;

namespace Delobytes.App.Backend.Billing.Application.Models;

/// <summary>
/// Current tenant plan, subscription state and its effective limits.
/// </summary>
public sealed class GetTenantPlanResponse
{
    public string PlanCode { get; set; } = default!;

    public string PlanName { get; set; } = default!;

    public bool PlanIsPublic { get; set; }

    public decimal Price { get; set; }

    public string Currency { get; set; } = "RUB";

    public int BillingPeriodMonths { get; set; } = 1;

    public string AssignmentSource { get; set; } = default!;

    public DateTimeOffset AssignedAt { get; set; }

    public string Status { get; set; } = default!;

    public DateTimeOffset? PeriodStart { get; set; }

    public DateTimeOffset? PeriodEnd { get; set; }

    public bool HasServiceAccess { get; set; }

    public TenantPlanLimitsResponse Limits { get; set; } = default!;
}

/// <summary>
/// Effective plan limits of a tenant.
/// </summary>
public sealed class TenantPlanLimitsResponse
{
    public int? MaxConnections { get; set; }

    public int? MaxUsers { get; set; }

    public int? MaxSkus { get; set; }

    public int? MaxOrdersPerPeriod { get; set; }

    public int MaxBackgroundJobsParallelism { get; set; }
}

/// <summary>
/// Response of the public paid plan catalog.
/// </summary>
public sealed class GetBillingPlansResponse
{
    public List<BillingPlanCatalogItemResponse> Items { get; set; } = new List<BillingPlanCatalogItemResponse>();
}

/// <summary>
/// A purchasable plan in the public catalog.
/// </summary>
public sealed class BillingPlanCatalogItemResponse
{
    public string Code { get; set; } = default!;

    public string Name { get; set; } = default!;

    public string? Description { get; set; }

    public decimal Price { get; set; }

    public string Currency { get; set; } = "RUB";

    public int BillingPeriodMonths { get; set; } = 1;

    public TenantPlanLimitsResponse Limits { get; set; } = default!;
}

/// <summary>
/// Response with tenant or back-office invoices.
/// </summary>
public sealed class GetInvoicesResponse
{
    public List<InvoiceResponse> Items { get; set; } = new List<InvoiceResponse>();
}

/// <summary>
/// Invoice summary exposed by the API.
/// </summary>
public sealed class InvoiceResponse
{
    public Guid Id { get; set; }

    public string Number { get; set; } = default!;

    public string Status { get; set; } = default!;

    public string PlanCode { get; set; } = default!;

    public string PlanName { get; set; } = default!;

    public int PeriodMonths { get; set; }

    public decimal UnitPrice { get; set; }

    public decimal Amount { get; set; }

    public decimal VatRatePercent { get; set; }

    public decimal VatAmount { get; set; }

    public string Currency { get; set; } = "RUB";

    public DateTimeOffset IssuedAt { get; set; }

    public DateTimeOffset DueAt { get; set; }

    public DateTimeOffset? PaidAt { get; set; }

    public DateTimeOffset? CanceledAt { get; set; }

    public bool IsOverdue { get; set; }
}

/// <summary>
/// Rendered invoice or act document.
/// </summary>
public sealed class InvoiceDocumentResponse
{
    public string FileName { get; set; } = default!;

    public string ContentType { get; set; } = "text/html; charset=utf-8";

    public string Content { get; set; } = default!;
}

/// <summary>
/// Subscription state returned by back-office commands.
/// </summary>
public sealed class AdminSubscriptionResponse
{
    public Guid TenantId { get; set; }

    public string PlanCode { get; set; } = default!;

    public string PlanName { get; set; } = default!;

    public string Status { get; set; } = default!;

    public DateTimeOffset? PeriodStart { get; set; }

    public DateTimeOffset? PeriodEnd { get; set; }

    public DateTimeOffset AssignedAt { get; set; }
}

/// <summary>
/// Party details stored as an immutable snapshot on billing documents.
/// </summary>
public sealed class BillingPartySnapshot
{
    public string LegalName { get; set; } = string.Empty;

    public string? LegalNameShort { get; set; }

    public string Inn { get; set; } = string.Empty;

    public string? Kpp { get; set; }

    public string? Ogrn { get; set; }

    public string? Ogrnip { get; set; }

    public string? LegalAddress { get; set; }

    public string? ActualAddress { get; set; }

    public string? DirectorName { get; set; }

    public string? Phone { get; set; }

    public string? Email { get; set; }

    public string? BankName { get; set; }

    public string? Bik { get; set; }

    public string? BankAccount { get; set; }

    public string? CorrespondentAccount { get; set; }
}

/// <summary>
/// Maps entities to API responses.
/// </summary>
public static class BillingResponseMapper
{
    public static GetTenantPlanResponse ToPlanResponse(TenantEntitlements entitlements)
    {
        return new GetTenantPlanResponse
        {
            PlanCode = entitlements.PlanCode,
            PlanName = entitlements.PlanName,
            PlanIsPublic = entitlements.PlanIsPublic,
            Price = entitlements.PlanPrice,
            Currency = entitlements.PlanCurrency,
            BillingPeriodMonths = entitlements.PlanBillingPeriodMonths,
            AssignmentSource = entitlements.AssignmentSource,
            AssignedAt = entitlements.AssignedAt,
            Status = entitlements.Status.ToString(),
            PeriodStart = entitlements.PeriodStart,
            PeriodEnd = entitlements.PeriodEnd,
            HasServiceAccess = entitlements.HasServiceAccess,
            Limits = new TenantPlanLimitsResponse
            {
                MaxConnections = entitlements.MaxConnections,
                MaxUsers = entitlements.MaxUsers,
                MaxSkus = entitlements.MaxSkus,
                MaxOrdersPerPeriod = entitlements.MaxOrdersPerPeriod,
                MaxBackgroundJobsParallelism = entitlements.MaxBackgroundJobsParallelism,
            },
        };
    }

    public static InvoiceResponse ToInvoiceResponse(Invoice invoice, DateTimeOffset now)
    {
        return new InvoiceResponse
        {
            Id = invoice.Id,
            Number = invoice.Number,
            Status = invoice.Status,
            PlanCode = invoice.PlanCode,
            PlanName = invoice.PlanName,
            PeriodMonths = invoice.PeriodMonths,
            UnitPrice = invoice.UnitPrice,
            Amount = invoice.Amount,
            VatRatePercent = invoice.VatRatePercent,
            VatAmount = invoice.VatAmount,
            Currency = invoice.Currency,
            IssuedAt = invoice.IssuedAt,
            DueAt = invoice.DueAt,
            PaidAt = invoice.PaidAt,
            CanceledAt = invoice.CanceledAt,
            IsOverdue = invoice.Status == InvoiceStatuses.Issued && invoice.DueAt < now,
        };
    }

    public static AdminSubscriptionResponse ToAdminSubscriptionResponse(
        TenantPlanAssignment assignment,
        DateTimeOffset now)
    {
        TenantSubscriptionStatus status = SubscriptionStatusResolver.Resolve(
            assignment.Status,
            assignment.PeriodEnd,
            now);

        return new AdminSubscriptionResponse
        {
            TenantId = assignment.TenantId,
            PlanCode = assignment.Plan.Code,
            PlanName = assignment.Plan.Name,
            Status = status.ToString(),
            PeriodStart = assignment.PeriodStart,
            PeriodEnd = assignment.PeriodEnd,
            AssignedAt = assignment.AssignedAt,
        };
    }
}
