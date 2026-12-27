using Delobytes.App.Backend.Billing.Application.Options;
using Delobytes.App.Backend.Billing.Domain;
using Delobytes.App.Backend.Billing.Domain.Entities;
using Delobytes.App.Backend.Billing.Infrastructure.Persistence;
using Delobytes.App.Backend.Billing.Infrastructure.Persistence.Repositories;
using Delobytes.App.Backend.Billing.Infrastructure.Services;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Contracts.Tenancy;
using Delobytes.Testing;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Delobytes.App.Backend.Tests.Application.Billing;

/// <summary>
/// Tests for the Billing legacy backfill: plan seeding, hidden legacy plan assignment and
/// preservation of each existing tenant's background job parallelism.
/// </summary>
public sealed class BillingLegacyBackfillTests
{
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task RunAsync_AssignsLegacyPlanAndPreservesParallelism_AndIsRepeatable()
    {
        BillingOptions options = new BillingOptions();
        Guid tenantWithDefaultParallelism = Guid.NewGuid();
        Guid tenantWithCustomParallelism = Guid.NewGuid();

        DbContextOptions<BillingDbContext> contextOptions = new DbContextOptionsBuilder<BillingDbContext>()
            .UseInMemoryDatabase("billing-backfill-" + Guid.NewGuid().ToString("N"))
            .Options;
        Mock<ITenantContext> tenantContext = new Mock<ITenantContext>();
        tenantContext.SetupGet(context => context.TenantId).Returns((Guid?)null);

        using BillingDbContext context = new BillingDbContext(contextOptions, tenantContext.Object);
        PlanCatalogSeeder seeder = new PlanCatalogSeeder(
            context,
            Microsoft.Extensions.Options.Options.Create(options),
            new FixedTimeProvider(Now));
        PlanRepository planRepository = new PlanRepository(context);
        TenantPlanStore planStore = new TenantPlanStore(context);
        FakeLegacySettingsReader reader = new FakeLegacySettingsReader(new List<TenantLegacySettings>
        {
            new TenantLegacySettings
            {
                TenantId = tenantWithDefaultParallelism,
                MaxBackgroundJobsParallelism = 1,
            },
            new TenantLegacySettings
            {
                TenantId = tenantWithCustomParallelism,
                MaxBackgroundJobsParallelism = 3,
            },
        });

        BillingLegacyBackfill backfill = new BillingLegacyBackfill(
            seeder,
            reader,
            planStore,
            planRepository,
            Microsoft.Extensions.Options.Options.Create(options),
            new FixedTimeProvider(Now),
            NullLogger<BillingLegacyBackfill>.Instance);

        await backfill.RunAsync(CancellationToken.None);
        await backfill.RunAsync(CancellationToken.None);

        List<Plan> plans = await context.Plans.OrderBy(plan => plan.Code).ToListAsync();
        plans.Should().HaveCount(2);
        Plan trialPlan = plans.Single(plan => plan.Code == options.DefaultPlanCode);
        Plan legacyPlan = plans.Single(plan => plan.Code == options.LegacyPlanCode);
        trialPlan.IsPublic.Should().BeTrue();
        legacyPlan.IsPublic.Should().BeFalse();
        legacyPlan.MaxConnections.Should().BeNull();
        legacyPlan.MaxUsers.Should().BeNull();
        legacyPlan.MaxSkus.Should().BeNull();
        legacyPlan.MaxOrdersPerPeriod.Should().BeNull();
        legacyPlan.MaxBackgroundJobsParallelism.Should().Be(options.LegacyPlanMaxBackgroundJobsParallelism);

        List<TenantPlanAssignment> assignments = await context.TenantPlanAssignments.ToListAsync();
        assignments.Should().HaveCount(2);
        assignments.Should().OnlyContain(assignment => assignment.PlanId == legacyPlan.Id);
        assignments.Should().OnlyContain(assignment => assignment.Source == PlanAssignmentSources.Legacy);

        List<TenantEntitlementOverride> overrides = await context.TenantEntitlementOverrides.ToListAsync();
        overrides.Should().ContainSingle();
        overrides[0].TenantId.Should().Be(tenantWithCustomParallelism);
        overrides[0].MaxBackgroundJobsParallelism.Should().Be(3);
    }

    private sealed class FakeLegacySettingsReader : ITenantLegacySettingsReader
    {
        private readonly IReadOnlyList<TenantLegacySettings> _items;

        public FakeLegacySettingsReader(IReadOnlyList<TenantLegacySettings> items)
        {
            _items = items;
        }

        public Task<IReadOnlyList<TenantLegacySettings>> GetPageAsync(
            Guid? afterTenantId,
            int pageSize,
            CancellationToken cancellationToken)
        {
            IEnumerable<TenantLegacySettings> query = _items;

            if (afterTenantId.HasValue)
            {
                Guid cursor = afterTenantId.Value;
                query = query.Where(item => item.TenantId.CompareTo(cursor) > 0);
            }

            IReadOnlyList<TenantLegacySettings> page = query
                .OrderBy(item => item.TenantId)
                .Take(pageSize)
                .ToList();

            return Task.FromResult(page);
        }
    }
}
