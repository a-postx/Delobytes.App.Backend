namespace Delobytes.App.Backend.Finance.Domain.Enums;

/// <summary>
/// Where a periodic expense came from. Manual entries are created by tenant users; the channel
/// values reserve the path for imported channel expenses.
/// </summary>
public enum PnlExpenseSource
{
    /// <summary>Entered by a tenant user.</summary>
    Manual = 0,

    /// <summary>Imported from a Wildberries finance report.</summary>
    WbReport = 1,

    /// <summary>Imported from Ozon accruals.</summary>
    OzonAccrual = 2,
}
