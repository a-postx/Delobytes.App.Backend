namespace Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.Ozon;

/// <summary>
/// A non-item storage accrual whose total amount differed from the fee reported on the same accrual.
/// </summary>
/// <param name="AccrualId">Ozon accrual identifier.</param>
/// <param name="TypeId">Non-item fee type identifier.</param>
/// <param name="TotalAmount">The total amount imported as the expense.</param>
/// <param name="FeeAmount">The fee amount reported in the non-item block.</param>
internal sealed record OzonAmountMismatch(
    long AccrualId,
    int TypeId,
    decimal TotalAmount,
    decimal? FeeAmount);
