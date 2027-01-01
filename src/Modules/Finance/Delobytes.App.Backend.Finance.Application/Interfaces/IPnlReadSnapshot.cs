namespace Delobytes.App.Backend.Finance.Application.Interfaces;

/// <summary>
/// Opens a repeatable-read scope for the several Finance reads of one page snapshot. The read and
/// expense stores share the scoped DbContext, so every block of the page sees one transaction
/// snapshot instead of a different import state per query.
/// </summary>
public interface IPnlReadSnapshot
{
    /// <summary>Starts the snapshot scope; dispose it after the last read of the page.</summary>
    public Task<IAsyncDisposable> BeginAsync(CancellationToken cancellationToken);
}
