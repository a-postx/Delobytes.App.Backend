namespace Delobytes.App.Backend.Billing.Application.Interfaces;

/// <summary>
/// Generates monotonic named sequence values for billing documents.
/// </summary>
public interface IBillingSequenceStore
{
    /// <summary>
    /// Returns the next value of the named sequence, starting at 1.
    /// </summary>
    /// <param name="sequenceName">Stable sequence name.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Next sequence value.</returns>
    public Task<long> NextAsync(string sequenceName, CancellationToken cancellationToken);
}
