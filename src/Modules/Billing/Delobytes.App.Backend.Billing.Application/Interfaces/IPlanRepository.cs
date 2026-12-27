using Delobytes.App.Backend.Billing.Application.Interfaces;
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

    /// <summary>
    /// Finds a plan by primary key.
    /// </summary>
    /// <param name="planId">Plan identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Plan or null.</returns>
    public Task<Plan?> FindByIdAsync(Guid planId, CancellationToken cancellationToken);

    /// <summary>
    /// Returns plans offered for purchase: public plans with a positive price.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Purchasable plans.</returns>
    public Task<IReadOnlyList<Plan>> GetPublicPaidPlansAsync(CancellationToken cancellationToken);

    public void Add(Plan plan);

    public void Remove(Plan plan);

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken);
}
