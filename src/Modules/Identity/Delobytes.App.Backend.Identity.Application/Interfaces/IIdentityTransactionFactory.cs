namespace Delobytes.App.Backend.Identity.Application.Interfaces;

/// <summary>
/// Opens transactions on the Identity database context of the current scope.
/// </summary>
public interface IIdentityTransactionFactory
{
    /// <summary>
    /// Begins a new transaction.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Transaction of the current scope.</returns>
    public Task<IIdentityTransaction> BeginAsync(CancellationToken cancellationToken);
}
