using Delobytes.App.Backend.Billing.Application.Interfaces;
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
/// Tests for the Billing legacy backfill: plan seeding, hidden legacy plan assignment to current
/// tenants, preservation of parallelism and removal of the retired trial plan.
/// </summary>
public sealed class BillingLegacyBackfillTests
{
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero);

    private static BillingDbContext CreateContext()
    {
        DbContextOptions<BillingDbContext> contextOptions = new DbContextOptionsBuilder<BillingDbContext>()
            .UseInMemoryDatabase("billing-backfill-" + Guid.NewGuid().ToString("N"))
            .Options;
        Mock<ITenantContext> tenantContext = new Mock<ITenantContext>();
        tenantContext.SetupGet(context => context.TenantId).Returns((Guid?)null);

        return new BillingDbContext(contextOptions, tenantContext.Object);
    }

    private static BillingLegacyBackfill CreateBackfill(
        BillingDbContext context,
        BillingOptions options,
        ITenantLegacySettingsReader reader)
    {
        return new BillingLegacyBackfill(
            new PlanCatalogSeeder(context, Microsoft.Extensions.Options.Options.Create(options), new FixedTimeProvider(Now)),
            reader,
            new TenantPlanStore(context),
            new PlanRepository(context),
            Microsoft.Extensions.Options.Options.Create(options),
            new FixedTimeProvider(Now),
            NullLogger<BillingLegacyBackfill>.Instance);
    }

    [Fact]
    public async Task RunAsync_AssignsLegacyPlanAndPreservesParallelism_AndIsRepeatable()
    {
        BillingOptions options = new BillingOptions
        {
            PaidPlans = new List<BillingPlanSeedOptions>(),
        };
        Guid tenantWithDefaultParallelism = Guid.NewGuid();
        Guid tenantWithCustomParallelism = Guid.NewGuid();
        using BillingDbContext context = CreateContext();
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

        BillingLegacyBackfill backfill = CreateBackfill(context, options, reader);
        await backfill.RunAsync(CancellationToken.None);
        await backfill.RunAsync(CancellationToken.None);

        List<Plan> plans = await context.Plans.OrderBy(plan => plan.Code).ToListAsync();
        plans.Should().HaveCount(2);
        Plan freePlan = plans.Single(plan => plan.Code == PlanCodes.Free);
        Plan legacyPlan = plans.Single(plan => plan.Code == PlanCodes.Legacy);
        freePlan.IsPublic.Should().BeTrue();
        freePlan.Price.Should().Be(0m);
        legacyPlan.IsPublic.Should().BeFalse();
        legacyPlan.MaxConnections.Should().BeNull();
        legacyPlan.MaxUsers.Should().BeNull();
        legacyPlan.MaxSkus.Should().BeNull();
        legacyPlan.MaxOrdersPerPeriod.Should().BeNull();
        legacyPlan.MaxBackgroundJobsParallelism.Should().Be(options.LegacyPlan.MaxBackgroundJobsParallelism);

        List<TenantPlanAssignment> assignments = await context.TenantPlanAssignments.ToListAsync();
        assignments.Should().HaveCount(2);
        assignments.Should().OnlyContain(assignment => assignment.PlanId == legacyPlan.Id);
        assignments.Should().OnlyContain(assignment => assignment.Source == PlanAssignmentSources.Legacy);
        assignments.Should().OnlyContain(assignment => assignment.Status == nameof(TenantSubscriptionStatus.Active));

        List<TenantEntitlementOverride> overrides = await context.TenantEntitlementOverrides.ToListAsync();
        overrides.Should().ContainSingle();
        overrides[0].TenantId.Should().Be(tenantWithCustomParallelism);
        overrides[0].MaxBackgroundJobsParallelism.Should().Be(3);
    }

    [Fact]
    public async Task RunAsync_MigratesTrialAssignmentsToLegacyAndRemovesTrialPlan()
    {
        BillingOptions options = new BillingOptions();
        Guid tenantId = Guid.NewGuid();
        using BillingDbContext context = CreateContext();
        Plan trialPlan = new Plan
        {
            Id = Guid.NewGuid(),
            Code = "trial",
            Name = "Пробный",
            Description = "Старый пробный тариф",
            IsPublic = true,
            Price = 0m,
            Currency = "RUB",
            BillingPeriodMonths = 1,
            MaxBackgroundJobsParallelism = 1,
            CreatedAt = Now,
            UpdatedAt = Now,
        };
        context.Plans.Add(trialPlan);
        context.TenantPlanAssignments.Add(new TenantPlanAssignment
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            PlanId = trialPlan.Id,
            Plan = trialPlan,
            Source = PlanAssignmentSources.Default,
            AssignedAt = Now.AddDays(-3),
            UpdatedAt = Now.AddDays(-3),
            Status = nameof(TenantSubscriptionStatus.Active),
        });
        await context.SaveChangesAsync(CancellationToken.None);
        FakeLegacySettingsReader reader = new FakeLegacySettingsReader(new List<TenantLegacySettings>
        {
            new TenantLegacySettings { TenantId = tenantId, MaxBackgroundJobsParallelism = 1 },
        });

        await CreateBackfill(context, options, reader).RunAsync(CancellationToken.None);

        TenantPlanAssignment assignment = await context.TenantPlanAssignments
            .Include(item => item.Plan)
            .SingleAsync(item => item.TenantId == tenantId);
        assignment.Plan.Code.Should().Be(PlanCodes.Legacy);
        assignment.Source.Should().Be(PlanAssignmentSources.Legacy);
        assignment.Status.Should().Be(nameof(TenantSubscriptionStatus.Active));
        assignment.PeriodStart.Should().BeNull();
        assignment.PeriodEnd.Should().BeNull();
        (await context.Plans.AnyAsync(plan => plan.Code == "trial")).Should().BeFalse();
        (await context.Plans.AnyAsync(plan => plan.Code == PlanCodes.Free)).Should().BeTrue();
    }

    [Fact]
    public async Task RunAsync_NewFreeTenantAssignment_IsNotOverwrittenAndGetsNoLegacyOverride()
    {
        BillingOptions options = new BillingOptions();
        Guid tenantId = Guid.NewGuid();
        using BillingDbContext context = CreateContext();
        await new PlanCatalogSeeder(
            context,
            Microsoft.Extensions.Options.Options.Create(options),
            new FixedTimeProvider(Now)).SeedPlansAsync(CancellationToken.None);
        Plan freePlan = await context.Plans.SingleAsync(plan => plan.Code == PlanCodes.Free);
        context.TenantPlanAssignments.Add(new TenantPlanAssignment
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            PlanId = freePlan.Id,
            Plan = freePlan,
            Source = PlanAssignmentSources.Default,
            AssignedAt = Now,
            UpdatedAt = Now,
            Status = nameof(TenantSubscriptionStatus.Active),
        });
        await context.SaveChangesAsync(CancellationToken.None);
        FakeLegacySettingsReader reader = new FakeLegacySettingsReader(new List<TenantLegacySettings>
        {
            new TenantLegacySettings { TenantId = tenantId, MaxBackgroundJobsParallelism = 4 },
        });

        await CreateBackfill(context, options, reader).RunAsync(CancellationToken.None);

        TenantPlanAssignment assignment = await context.TenantPlanAssignments
            .Include(item => item.Plan)
            .SingleAsync(item => item.TenantId == tenantId);
        assignment.Plan.Code.Should().Be(PlanCodes.Free);
        assignment.Source.Should().Be(PlanAssignmentSources.Default);
        (await context.TenantEntitlementOverrides.CountAsync()).Should().Be(0);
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
