namespace Delobytes.App.Backend.Contracts.Tenancy;

/// <summary>
/// Reads the issuer requisites version effective at a given instant.
/// </summary>
public interface IIssuerRequisitesProvider
{
    /// <summary>
    /// Returns the latest issuer requisites version whose <c>ValidFrom</c> is not later than the
    /// given instant, or <see langword="null"/> when no version is effective yet.
    /// </summary>
    /// <param name="at">Instant to resolve the effective version for.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Active issuer requisites or null.</returns>
    public Task<IssuerRequisitesSnapshot?> GetActiveAsync(DateTimeOffset at, CancellationToken cancellationToken);
}
