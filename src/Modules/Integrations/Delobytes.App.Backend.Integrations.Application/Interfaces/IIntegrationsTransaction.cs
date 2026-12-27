namespace Delobytes.App.Backend.Integrations.Application.Interfaces;

/// <summary>
/// Transaction of the Integrations database context.
/// </summary>
public interface IIntegrationsTransaction : IAsyncDisposable
{
    public Task CommitAsync(CancellationToken cancellationToken);

    public Task RollbackAsync(CancellationToken cancellationToken);
}
