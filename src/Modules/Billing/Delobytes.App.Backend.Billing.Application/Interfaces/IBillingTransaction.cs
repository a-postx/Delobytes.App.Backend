namespace Delobytes.App.Backend.Billing.Application.Interfaces;

/// <summary>
/// Transaction of the Billing database context of the current scope.
/// </summary>
public interface IBillingTransaction : IAsyncDisposable
{
    /// <summary>
    /// Commits the transaction.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the operation.</returns>
    public Task CommitAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Rolls the transaction back if it has not been completed yet.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the operation.</returns>
    public Task RollbackAsync(CancellationToken cancellationToken);
}
