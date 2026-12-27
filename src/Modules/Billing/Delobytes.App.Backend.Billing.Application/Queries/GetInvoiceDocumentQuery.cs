using Delobytes.App.Backend.Billing.Application.Interfaces;
using Delobytes.App.Backend.Billing.Application.Models;
using Delobytes.App.Backend.Billing.Contracts.Errors;
using Delobytes.App.Backend.Billing.Domain.Entities;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Interfaces;
using MediatR;

namespace Delobytes.App.Backend.Billing.Application.Queries;

/// <summary>
/// Returns a printable invoice or act document for the current tenant.
/// </summary>
public class GetInvoiceDocumentQuery : IRequest<InvoiceDocumentResponse>
{
    public Guid InvoiceId { get; set; }

    /// <summary>
    /// Gets or sets the document kind: <c>invoice</c> or <c>act</c>.
    /// </summary>
    public string Kind { get; set; } = default!;
}

/// <summary>
/// Handles <see cref="GetInvoiceDocumentQuery"/>.
/// </summary>
public class GetInvoiceDocumentQueryHandler : IRequestHandler<GetInvoiceDocumentQuery, InvoiceDocumentResponse>
{
    private readonly ITenantContext _tenantContext;
    private readonly IInvoiceRepository _invoiceRepository;
    private readonly IBillingDocumentRenderer _documentRenderer;

    public GetInvoiceDocumentQueryHandler(
        ITenantContext tenantContext,
        IInvoiceRepository invoiceRepository,
        IBillingDocumentRenderer documentRenderer)
    {
        _tenantContext = tenantContext;
        _invoiceRepository = invoiceRepository;
        _documentRenderer = documentRenderer;
    }

    /// <inheritdoc/>
    public async Task<InvoiceDocumentResponse> Handle(GetInvoiceDocumentQuery request, CancellationToken cancellationToken)
    {
        Guid tenantId = _tenantContext.TenantId
            ?? throw new UnauthorizedAccessException("Пользователь не аутентифицирован.");

        Invoice? invoice = await _invoiceRepository.FindByIdForTenantAsync(
            request.InvoiceId,
            tenantId,
            cancellationToken) ?? throw new AppException(BillingErrorCodes.InvoiceNotFound);

        string kind = request.Kind?.Trim().ToLowerInvariant() ?? string.Empty;

        if (kind == "invoice")
        {
            return new InvoiceDocumentResponse
            {
                FileName = $"invoice-{invoice.Number}.html",
                Content = _documentRenderer.RenderInvoice(invoice),
            };
        }

        if (kind == "act")
        {
            if (invoice.Status != InvoiceStatuses.Paid)
            {
                throw new AppException(BillingErrorCodes.ActNotAvailable);
            }

            return new InvoiceDocumentResponse
            {
                FileName = $"act-{invoice.Number}.html",
                Content = _documentRenderer.RenderAct(invoice),
            };
        }

        throw new AppException(ErrorCodes.Common.ValidationFailed, "Неизвестный тип документа.");
    }
}
