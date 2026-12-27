using Delobytes.App.Backend.Billing.Application.Interfaces;
using Delobytes.App.Backend.Billing.Application.Models;
using Delobytes.App.Backend.Billing.Domain.Entities;
using Delobytes.App.Backend.Contracts.Interfaces;
using MediatR;

namespace Delobytes.App.Backend.Billing.Application.Queries;

/// <summary>
/// Returns invoices raised for the current tenant.
/// </summary>
public class GetTenantInvoicesQuery : IRequest<GetInvoicesResponse>
{
}

/// <summary>
/// Handles <see cref="GetTenantInvoicesQuery"/>.
/// </summary>
public class GetTenantInvoicesQueryHandler : IRequestHandler<GetTenantInvoicesQuery, GetInvoicesResponse>
{
    private readonly ITenantContext _tenantContext;
    private readonly IInvoiceRepository _invoiceRepository;
    private readonly TimeProvider _timeProvider;

    public GetTenantInvoicesQueryHandler(
        ITenantContext tenantContext,
        IInvoiceRepository invoiceRepository,
        TimeProvider timeProvider)
    {
        _tenantContext = tenantContext;
        _invoiceRepository = invoiceRepository;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    public async Task<GetInvoicesResponse> Handle(GetTenantInvoicesQuery request, CancellationToken cancellationToken)
    {
        Guid tenantId = _tenantContext.TenantId
            ?? throw new UnauthorizedAccessException("Пользователь не аутентифицирован.");
        DateTimeOffset now = _timeProvider.GetUtcNow();

        List<Invoice> invoices = await _invoiceRepository.GetByTenantAsync(tenantId, cancellationToken);

        return new GetInvoicesResponse
        {
            Items = invoices
                .Select(invoice => BillingResponseMapper.ToInvoiceResponse(invoice, now))
                .ToList(),
        };
    }
}
