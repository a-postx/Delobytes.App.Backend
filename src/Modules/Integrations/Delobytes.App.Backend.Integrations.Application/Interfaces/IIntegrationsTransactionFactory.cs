namespace Delobytes.App.Backend.Integrations.Application.Interfaces;

/// <summary>
/// Opens transactions on the Integrations database context of the current scope.
/// </summary>
public interface IIntegrationsTransactionFactory
{
    /// <summary>
    /// Begins a new transaction.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Transaction of the current scope.</returns>
    public Task<IIntegrationsTransaction> BeginAsync(CancellationToken cancellationToken);
}
