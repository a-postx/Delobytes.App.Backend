using Delobytes.App.Backend.Billing.Application.Interfaces;
using Delobytes.App.Backend.Billing.Application.Models;
using Delobytes.App.Backend.Billing.Domain.Entities;
using MediatR;

namespace Delobytes.App.Backend.Billing.Application.Queries;

/// <summary>
/// Lists invoices across tenants for the back office.
/// </summary>
public class GetAdminInvoicesQuery : IRequest<GetInvoicesResponse>
{
    public string? Status { get; set; }

    public Guid? TenantId { get; set; }
}

/// <summary>
/// Handles <see cref="GetAdminInvoicesQuery"/>.
/// </summary>
public class GetAdminInvoicesQueryHandler : IRequestHandler<GetAdminInvoicesQuery, GetInvoicesResponse>
{
    private readonly IInvoiceRepository _invoiceRepository;
    private readonly TimeProvider _timeProvider;

    public GetAdminInvoicesQueryHandler(IInvoiceRepository invoiceRepository, TimeProvider timeProvider)
    {
        _invoiceRepository = invoiceRepository;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    public async Task<GetInvoicesResponse> Handle(GetAdminInvoicesQuery request, CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        List<Invoice> invoices = await _invoiceRepository.GetAdminListAsync(
            request.Status,
            request.TenantId,
            cancellationToken);

        return new GetInvoicesResponse
        {
            Items = invoices
                .Select(invoice => BillingResponseMapper.ToInvoiceResponse(invoice, now))
                .ToList(),
        };
    }
}
