namespace Delobytes.App.Backend.Billing.Application.Interfaces;

/// <summary>
/// Opens transactions on the Billing database context of the current scope.
/// </summary>
public interface IBillingTransactionFactory
{
    /// <summary>
    /// Begins a new transaction.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Transaction of the current scope.</returns>
    public Task<IBillingTransaction> BeginAsync(CancellationToken cancellationToken);
}
