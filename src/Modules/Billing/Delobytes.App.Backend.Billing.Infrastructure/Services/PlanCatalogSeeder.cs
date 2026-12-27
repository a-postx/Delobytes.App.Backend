using Delobytes.App.Backend.Billing.Application.Options;
using Delobytes.App.Backend.Billing.Domain;
using Delobytes.App.Backend.Billing.Domain.Entities;
using Delobytes.App.Backend.Billing.Infrastructure.Persistence;
using Delobytes.App.Backend.Contracts.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Delobytes.App.Backend.Billing.Infrastructure.Services;

/// <summary>
/// Ensures the default and legacy plans exist in the plan catalog.
/// </summary>
public sealed class PlanCatalogSeeder
{
    private readonly BillingDbContext _context;
    private readonly BillingOptions _options;
    private readonly TimeProvider _timeProvider;

    public PlanCatalogSeeder(
        BillingDbContext context,
        IOptions<BillingOptions> options,
        TimeProvider timeProvider)
    {
        _context = context;
        _options = options.Value;
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Inserts the seeded plans when they are missing. Existing rows are left unchanged so an
    /// operator's later tuning of a plan is not overwritten on every startup.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the operation.</returns>
    public async Task SeedPlansAsync(CancellationToken cancellationToken = default)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        bool changed = false;

        if (string.Equals(_options.DefaultPlanCode, _options.LegacyPlanCode, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Default and legacy plan codes must differ.");
        }

        Plan? defaultPlan = await _context.Plans
            .FirstOrDefaultAsync(plan => plan.Code == _options.DefaultPlanCode, cancellationToken);

        if (defaultPlan is null)
        {
            _context.Plans.Add(new Plan
            {
                Id = EntityId.New(),
                Code = _options.DefaultPlanCode,
                Name = _options.DefaultPlanName,
                Description = _options.DefaultPlanDescription,
                IsPublic = true,
                MaxConnections = _options.DefaultPlanMaxConnections,
                MaxUsers = _options.DefaultPlanMaxUsers,
                MaxSkus = _options.DefaultPlanMaxSkus,
                MaxOrdersPerPeriod = _options.DefaultPlanMaxOrdersPerPeriod,
                MaxBackgroundJobsParallelism = _options.DefaultPlanMaxBackgroundJobsParallelism,
                CreatedAt = now,
                UpdatedAt = now,
            });

            changed = true;
        }

        Plan? legacyPlan = await _context.Plans
            .FirstOrDefaultAsync(plan => plan.Code == _options.LegacyPlanCode, cancellationToken);

        if (legacyPlan is null)
        {
            _context.Plans.Add(new Plan
            {
                Id = EntityId.New(),
                Code = _options.LegacyPlanCode,
                Name = _options.LegacyPlanName,
                Description = _options.LegacyPlanDescription,
                IsPublic = false,
                MaxConnections = null,
                MaxUsers = null,
                MaxSkus = null,
                MaxOrdersPerPeriod = null,
                MaxBackgroundJobsParallelism = _options.LegacyPlanMaxBackgroundJobsParallelism,
                CreatedAt = now,
                UpdatedAt = now,
            });

            changed = true;
        }

        if (changed)
        {
            await _context.SaveChangesAsync(cancellationToken);
        }
    }
}
