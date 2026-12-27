using Delobytes.App.Backend.Billing.Application.Options;
using Delobytes.App.Backend.Billing.Domain.Entities;
using Delobytes.App.Backend.Billing.Infrastructure.Persistence;
using Delobytes.App.Backend.Contracts.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Delobytes.App.Backend.Billing.Infrastructure.Services;

/// <summary>
/// Ensures the free, legacy and configured paid plans exist in the plan catalog.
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
    /// Inserts missing plans and fixes identifying attributes of the seeded plans. Existing paid
    /// plan prices and limits are left unchanged so an operator's tuning is not overwritten.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the operation.</returns>
    public async Task SeedPlansAsync(CancellationToken cancellationToken = default)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        bool changed = false;

        ValidateCodes();

        Plan? freePlan = await _context.Plans
            .FirstOrDefaultAsync(plan => plan.Code == _options.FreePlan.Code, cancellationToken);

        if (freePlan is null)
        {
            _context.Plans.Add(BuildPlan(_options.FreePlan, now));
            changed = true;
        }
        else if (!freePlan.IsPublic || freePlan.Price != 0 || freePlan.BillingPeriodMonths <= 0)
        {
            freePlan.IsPublic = true;
            freePlan.Price = 0;
            if (freePlan.BillingPeriodMonths <= 0)
            {
                freePlan.BillingPeriodMonths = 1;
            }

            freePlan.UpdatedAt = now;
            changed = true;
        }

        Plan? legacyPlan = await _context.Plans
            .FirstOrDefaultAsync(plan => plan.Code == _options.LegacyPlan.Code, cancellationToken);

        if (legacyPlan is null)
        {
            _context.Plans.Add(BuildPlan(_options.LegacyPlan, now));
            changed = true;
        }
        else if (legacyPlan.IsPublic || legacyPlan.Price != 0)
        {
            legacyPlan.IsPublic = false;
            legacyPlan.Price = 0;
            legacyPlan.UpdatedAt = now;
            changed = true;
        }

        HashSet<string> paidCodes = new HashSet<string>(StringComparer.Ordinal);
        foreach (BillingPlanSeedOptions seed in _options.PaidPlans)
        {
            if (string.IsNullOrWhiteSpace(seed.Code) || !paidCodes.Add(seed.Code))
            {
                continue;
            }

            if (string.Equals(seed.Code, _options.FreePlan.Code, StringComparison.Ordinal)
                || string.Equals(seed.Code, _options.LegacyPlan.Code, StringComparison.Ordinal))
            {
                continue;
            }

            Plan? existing = await _context.Plans
                .FirstOrDefaultAsync(plan => plan.Code == seed.Code, cancellationToken);

            if (existing is not null)
            {
                continue;
            }

            _context.Plans.Add(BuildPlan(seed, now));
            changed = true;
        }

        if (changed)
        {
            await _context.SaveChangesAsync(cancellationToken);
        }
    }

    private void ValidateCodes()
    {
        if (string.IsNullOrWhiteSpace(_options.FreePlan.Code)
            || string.IsNullOrWhiteSpace(_options.LegacyPlan.Code)
            || string.Equals(_options.FreePlan.Code, _options.LegacyPlan.Code, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Free and legacy plan codes must be non-empty and different.");
        }
    }

    private static Plan BuildPlan(BillingPlanSeedOptions seed, DateTimeOffset now)
    {
        return new Plan
        {
            Id = EntityId.New(),
            Code = seed.Code,
            Name = seed.Name,
            Description = seed.Description,
            IsPublic = seed.IsPublic,
            Price = seed.Price,
            Currency = string.IsNullOrWhiteSpace(seed.Currency) ? "RUB" : seed.Currency,
            BillingPeriodMonths = seed.BillingPeriodMonths > 0 ? seed.BillingPeriodMonths : 1,
            MaxConnections = seed.MaxConnections,
            MaxUsers = seed.MaxUsers,
            MaxSkus = seed.MaxSkus,
            MaxOrdersPerPeriod = seed.MaxOrdersPerPeriod,
            MaxBackgroundJobsParallelism = seed.MaxBackgroundJobsParallelism,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }
}
