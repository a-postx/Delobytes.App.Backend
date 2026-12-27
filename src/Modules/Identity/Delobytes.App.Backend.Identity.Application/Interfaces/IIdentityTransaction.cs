namespace Delobytes.App.Backend.Identity.Application.Interfaces;

/// <summary>
/// Transaction spanning several Identity changes that must commit or roll back together.
/// </summary>
public interface IIdentityTransaction : IAsyncDisposable
{
    public Task CommitAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Rolls the transaction back. A transaction that already committed or was already disposed
    /// is left alone so a failure after commit does not mask the original exception.
    /// </summary>
    public Task RollbackAsync(CancellationToken cancellationToken);
}
