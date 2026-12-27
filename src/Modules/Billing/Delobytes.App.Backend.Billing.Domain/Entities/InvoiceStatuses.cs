namespace Delobytes.App.Backend.Billing.Domain.Entities;

/// <summary>
/// Invoice lifecycle state.
/// </summary>
public static class InvoiceStatuses
{
    public const string Issued = "Issued";

    public const string Paid = "Paid";

    public const string Canceled = "Canceled";
}
