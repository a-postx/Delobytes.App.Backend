using Delobytes.App.Backend.Billing.Application.Interfaces;
using Delobytes.App.Backend.Billing.Application.Options;
using Delobytes.App.Backend.Billing.Domain;
using Delobytes.App.Backend.Billing.Domain.Entities;
using Delobytes.App.Backend.Contracts.Identity;
using Delobytes.App.Backend.Contracts.Tenancy;
using Microsoft.Extensions.Options;

namespace Delobytes.App.Backend.Billing.Infrastructure.Services;

/// <summary>
/// Assigns the free plan to a newly created tenant. The free plan has no time limit.
/// </summary>
public sealed class TenantPlanProvisioner : ITenantPlanProvisioner
{
    private readonly ITenantPlanStore _planStore;
    private readonly IPlanRepository _planRepository;
    private readonly BillingOptions _options;
    private readonly TimeProvider _timeProvider;

    public TenantPlanProvisioner(
        ITenantPlanStore planStore,
        IPlanRepository planRepository,
        IOptions<BillingOptions> options,
        TimeProvider timeProvider)
    {
        _planStore = planStore;
        _planRepository = planRepository;
        _options = options.Value;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    public async Task AssignDefaultPlanAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        if (tenantId == Guid.Empty)
        {
            throw new ArgumentException("Tenant identifier must not be empty.", nameof(tenantId));
        }

        TenantPlanAssignment? existing = await _planStore.FindAssignmentAsync(tenantId, cancellationToken);

        if (existing is not null)
        {
            return;
        }

        string planCode = _options.FreePlan.Code;
        Plan plan = await _planRepository.FindByCodeAsync(planCode, cancellationToken)
            ?? throw new InvalidOperationException($"Free billing plan '{planCode}' is not seeded.");

        DateTimeOffset now = _timeProvider.GetUtcNow();
        TenantPlanAssignment assignment = new TenantPlanAssignment
        {
            Id = EntityId.New(),
            TenantId = tenantId,
            PlanId = plan.Id,
            Source = PlanAssignmentSources.Default,
            AssignedAt = now,
            UpdatedAt = now,
            Status = TenantSubscriptionStatus.Active.ToString(),
        };

        _planStore.AddAssignment(assignment);
        await _planStore.SaveChangesAsync(cancellationToken);
    }
}
