using Delobytes.App.Backend.Billing.Application.Interfaces;
using Delobytes.App.Backend.Billing.Application.Options;
using Delobytes.App.Backend.Billing.Domain;
using Delobytes.App.Backend.Billing.Domain.Entities;
using Delobytes.App.Backend.Contracts.Identity;
using Delobytes.App.Backend.Contracts.Tenancy;
using Microsoft.Extensions.Options;

namespace Delobytes.App.Backend.Billing.Infrastructure.Services;

/// <summary>
/// Assigns the seeded default plan to a newly created tenant.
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

        Plan plan = await _planRepository.FindByCodeAsync(_options.DefaultPlanCode, cancellationToken)
            ?? throw new InvalidOperationException(
                $"Default billing plan '{_options.DefaultPlanCode}' is not seeded.");

        TenantPlanAssignment assignment = new TenantPlanAssignment
        {
            Id = EntityId.New(),
            TenantId = tenantId,
            PlanId = plan.Id,
            Source = PlanAssignmentSources.Default,
            AssignedAt = _timeProvider.GetUtcNow(),
        };

        _planStore.AddAssignment(assignment);
        await _planStore.SaveChangesAsync(cancellationToken);
    }
}
