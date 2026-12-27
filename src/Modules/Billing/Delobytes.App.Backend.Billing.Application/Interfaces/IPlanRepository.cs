using Delobytes.App.Backend.Billing.Domain.Entities;

namespace Delobytes.App.Backend.Billing.Application.Interfaces;

/// <summary>
/// Repository of the global plan catalog.
/// </summary>
public interface IPlanRepository
{
    /// <summary>
    /// Finds a plan by its stable code.
    /// </summary>
    /// <param name="code">Plan code.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Plan or null.</returns>
    public Task<Plan?> FindByCodeAsync(string code, CancellationToken cancellationToken);

    public void Add(Plan plan);

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken);
}
