using Delobytes.App.Backend.Billing.Application.Interfaces;
using Delobytes.App.Backend.Billing.Application.Options;
using Delobytes.App.Backend.Billing.Domain;
using Delobytes.App.Backend.Billing.Domain.Entities;
using Delobytes.App.Backend.Billing.Infrastructure.Services;
using Delobytes.App.Backend.Contracts.Identity;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Contracts.Tenancy;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Delobytes.App.Backend.Billing.Infrastructure.Persistence;

/// <summary>
/// Seeds the plan catalog, assigns the hidden legacy plan to every current tenant and removes the
/// retired trial plan. Preserves each legacy tenant's current background job parallelism.
/// </summary>
public sealed class BillingLegacyBackfill : IDataBackfill
{
    private const string RetiredTrialPlanCode = "trial";

    private const string LegacyOverrideReason =
        "Текущий лимит параллельных фоновых задач до внедрения тарифов.";

    private readonly PlanCatalogSeeder _seeder;
    private readonly ITenantLegacySettingsReader _legacySettingsReader;
    private readonly ITenantPlanStore _planStore;
    private readonly IPlanRepository _planRepository;
    private readonly BillingOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<BillingLegacyBackfill> _logger;

    public BillingLegacyBackfill(
        PlanCatalogSeeder seeder,
        ITenantLegacySettingsReader legacySettingsReader,
        ITenantPlanStore planStore,
        IPlanRepository planRepository,
        IOptions<BillingOptions> options,
        TimeProvider timeProvider,
        ILogger<BillingLegacyBackfill> logger)
    {
        _seeder = seeder;
        _legacySettingsReader = legacySettingsReader;
        _planStore = planStore;
        _planRepository = planRepository;
        _options = options.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <inheritdoc/>
    public string Name => "Billing: seed plans, assign legacy to current tenants and retire trial";

    /// <inheritdoc/>
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        await _seeder.SeedPlansAsync(cancellationToken);

        Plan legacyPlan = await _planRepository.FindByCodeAsync(_options.LegacyPlan.Code, cancellationToken)
            ?? throw new InvalidOperationException(
                $"Legacy billing plan '{_options.LegacyPlan.Code}' is not seeded.");

        Guid? cursor = null;
        int processed = 0;
        int assigned = 0;
        int overrides = 0;
        int migratedFromTrial = 0;

        while (true)
        {
            IReadOnlyList<TenantLegacySettings> page = await _legacySettingsReader.GetPageAsync(
                cursor,
                _options.BackfillTenantPageSize,
                cancellationToken);

            foreach (TenantLegacySettings settings in page)
            {
                processed++;

                (bool assignmentAdded, bool overrideAdded, bool migrated) = await AssignTenantAsync(
                    settings,
                    legacyPlan,
                    cancellationToken);

                if (assignmentAdded)
                {
                    assigned++;
                }

                if (overrideAdded)
                {
                    overrides++;
                }

                if (migrated)
                {
                    migratedFromTrial++;
                }
            }

            if (page.Count < _options.BackfillTenantPageSize)
            {
                break;
            }

            cursor = page[page.Count - 1].TenantId;
        }

        bool trialRemoved = await RemoveTrialPlanAsync(cancellationToken);

        _logger.LogInformation(
            "Billing legacy backfill: processed {Processed} tenant(s), assigned legacy plan to {Assigned}, " +
            "migrated {MigratedFromTrial} from trial, created {Overrides} parallelism override(s), " +
            "removed retired trial plan: {TrialRemoved}.",
            processed,
            assigned,
            migratedFromTrial,
            overrides,
            trialRemoved);
    }

    private async Task<(bool AssignmentAdded, bool OverrideAdded, bool MigratedFromTrial)> AssignTenantAsync(
        TenantLegacySettings settings,
        Plan legacyPlan,
        CancellationToken cancellationToken)
    {
        bool assignmentAdded = false;
        bool overrideAdded = false;
        bool migratedFromTrial = false;
        DateTimeOffset now = _timeProvider.GetUtcNow();

        TenantPlanAssignment? assignment =
            await _planStore.FindAssignmentAsync(settings.TenantId, cancellationToken);

        if (assignment is null)
        {
            _planStore.AddAssignment(new TenantPlanAssignment
            {
                Id = EntityId.New(),
                TenantId = settings.TenantId,
                PlanId = legacyPlan.Id,
                Source = PlanAssignmentSources.Legacy,
                AssignedAt = now,
                UpdatedAt = now,
                Status = TenantSubscriptionStatus.Active.ToString(),
            });

            assignmentAdded = true;
        }
        else if (string.Equals(assignment.Plan.Code, RetiredTrialPlanCode, StringComparison.Ordinal))
        {
            assignment.PlanId = legacyPlan.Id;
            assignment.Plan = legacyPlan;
            assignment.Source = PlanAssignmentSources.Legacy;
            assignment.Status = TenantSubscriptionStatus.Active.ToString();
            assignment.PeriodStart = null;
            assignment.PeriodEnd = null;
            assignment.UpdatedAt = now;
            migratedFromTrial = true;
        }

        bool isLegacyNow = assignmentAdded
            || migratedFromTrial
            || (assignment is not null
                && string.Equals(assignment.Plan.Code, _options.LegacyPlan.Code, StringComparison.Ordinal));

        if (isLegacyNow)
        {
            TenantEntitlementOverride? existingOverride =
                await _planStore.FindOverrideAsync(settings.TenantId, cancellationToken);

            if (existingOverride is null
                && settings.MaxBackgroundJobsParallelism != legacyPlan.MaxBackgroundJobsParallelism)
            {
                _planStore.AddOverride(new TenantEntitlementOverride
                {
                    Id = EntityId.New(),
                    TenantId = settings.TenantId,
                    MaxBackgroundJobsParallelism = settings.MaxBackgroundJobsParallelism,
                    Reason = LegacyOverrideReason,
                    CreatedAt = now,
                    UpdatedAt = now,
                });

                overrideAdded = true;
            }
        }

        if (assignmentAdded || overrideAdded || migratedFromTrial)
        {
            await _planStore.SaveChangesAsync(cancellationToken);
        }

        return (assignmentAdded, overrideAdded, migratedFromTrial);
    }

    private async Task<bool> RemoveTrialPlanAsync(CancellationToken cancellationToken)
    {
        Plan? trialPlan = await _planRepository.FindByCodeAsync(RetiredTrialPlanCode, cancellationToken);

        if (trialPlan is null)
        {
            return false;
        }

        _planRepository.Remove(trialPlan);
        await _planRepository.SaveChangesAsync(cancellationToken);
        return true;
    }
}
