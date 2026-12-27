using Delobytes.App.Backend.Billing.Application.Interfaces;
using Delobytes.App.Backend.Billing.Domain.Entities;
using Delobytes.App.Backend.Billing.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Delobytes.App.Backend.Billing.Infrastructure.Persistence.Repositories;

/// <summary>
/// EF Core repository of the global plan catalog.
/// </summary>
public sealed class PlanRepository : IPlanRepository
{
    private readonly BillingDbContext _context;

    public PlanRepository(BillingDbContext context)
    {
        _context = context;
    }

    /// <inheritdoc/>
    public Task<Plan?> FindByCodeAsync(string code, CancellationToken cancellationToken)
    {
        return _context.Plans.FirstOrDefaultAsync(plan => plan.Code == code, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<Plan?> FindByIdAsync(Guid planId, CancellationToken cancellationToken)
    {
        return _context.Plans.FirstOrDefaultAsync(plan => plan.Id == planId, cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<Plan>> GetPublicPaidPlansAsync(CancellationToken cancellationToken)
    {
        return await _context.Plans
            .Where(plan => plan.IsPublic && plan.Price > 0)
            .OrderBy(plan => plan.Price)
            .ThenBy(plan => plan.Name)
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public void Add(Plan plan)
    {
        _context.Plans.Add(plan);
    }

    /// <inheritdoc/>
    public void Remove(Plan plan)
    {
        _context.Plans.Remove(plan);
    }

    /// <inheritdoc/>
    public Task<int> SaveChangesAsync(CancellationToken cancellationToken)
    {
        return _context.SaveChangesAsync(cancellationToken);
    }
}
