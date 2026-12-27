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
/// Seeds the plan catalog and assigns the hidden legacy plan to tenants that existed before plans
/// were introduced, preserving each tenant's current background job parallelism.
/// </summary>
public sealed class BillingLegacyBackfill : IDataBackfill
{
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
    public string Name => "Billing: seed plans and assign the legacy plan to existing tenants";

    /// <inheritdoc/>
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        await _seeder.SeedPlansAsync(cancellationToken);

        Plan legacyPlan = await _planRepository.FindByCodeAsync(_options.LegacyPlanCode, cancellationToken)
            ?? throw new InvalidOperationException(
                $"Legacy billing plan '{_options.LegacyPlanCode}' is not seeded.");

        Guid? cursor = null;
        int processed = 0;
        int assigned = 0;
        int overrides = 0;

        while (true)
        {
            IReadOnlyList<TenantLegacySettings> page = await _legacySettingsReader.GetPageAsync(
                cursor,
                _options.BackfillTenantPageSize,
                cancellationToken);

            foreach (TenantLegacySettings settings in page)
            {
                processed++;

                (bool assignmentAdded, bool overrideAdded) = await AssignTenantAsync(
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
            }

            if (page.Count < _options.BackfillTenantPageSize)
            {
                break;
            }

            cursor = page[page.Count - 1].TenantId;
        }

        _logger.LogInformation(
            "Billing legacy backfill: processed {Processed} tenant(s), assigned legacy plan to {Assigned}, " +
            "created {Overrides} parallelism override(s).",
            processed,
            assigned,
            overrides);
    }

    private async Task<(bool AssignmentAdded, bool OverrideAdded)> AssignTenantAsync(
        TenantLegacySettings settings,
        Plan legacyPlan,
        CancellationToken cancellationToken)
    {
        bool assignmentAdded = false;
        bool overrideAdded = false;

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
                AssignedAt = _timeProvider.GetUtcNow(),
            });

            assignmentAdded = true;
        }

        TenantEntitlementOverride? existingOverride =
            await _planStore.FindOverrideAsync(settings.TenantId, cancellationToken);

        if (existingOverride is null
            && settings.MaxBackgroundJobsParallelism != legacyPlan.MaxBackgroundJobsParallelism)
        {
            DateTimeOffset now = _timeProvider.GetUtcNow();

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

        if (assignmentAdded || overrideAdded)
        {
            await _planStore.SaveChangesAsync(cancellationToken);
        }

        return (assignmentAdded, overrideAdded);
    }
}
