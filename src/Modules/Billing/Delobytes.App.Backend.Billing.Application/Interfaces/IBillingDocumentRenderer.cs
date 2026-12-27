using Delobytes.App.Backend.Billing.Domain.Entities;

namespace Delobytes.App.Backend.Billing.Application.Interfaces;

/// <summary>
/// Renders printable HTML documents for invoices and acts.
/// </summary>
public interface IBillingDocumentRenderer
{
    /// <summary>
    /// Renders the invoice document.
    /// </summary>
    /// <param name="invoice">Invoice with snapshots.</param>
    /// <returns>Printable HTML.</returns>
    public string RenderInvoice(Invoice invoice);

    /// <summary>
    /// Renders the act of rendered services.
    /// </summary>
    /// <param name="invoice">Paid invoice with snapshots.</param>
    /// <returns>Printable HTML.</returns>
    public string RenderAct(Invoice invoice);
}
