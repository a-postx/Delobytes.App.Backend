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
using Moq;

namespace Delobytes.App.Backend.Tests.Application.Billing;

/// <summary>
/// Tests for the plan catalog seeder and new tenant free-plan provisioning.
/// </summary>
public sealed class PlanCatalogSeederAndProvisionerTests
{
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero);

    private static BillingDbContext CreateContext()
    {
        Mock<ITenantContext> tenantContext = new Mock<ITenantContext>();
        tenantContext.SetupGet(context => context.TenantId).Returns((Guid?)null);
        DbContextOptions<BillingDbContext> options = new DbContextOptionsBuilder<BillingDbContext>()
            .UseInMemoryDatabase("billing-catalog-" + Guid.NewGuid().ToString("N"))
            .Options;

        return new BillingDbContext(options, tenantContext.Object);
    }

    private static PlanCatalogSeeder CreateSeeder(BillingDbContext context, BillingOptions options)
    {
        return new PlanCatalogSeeder(
            context,
            Microsoft.Extensions.Options.Options.Create(options),
            new FixedTimeProvider(Now));
    }

    private static TenantPlanProvisioner CreateProvisioner(
        BillingDbContext context,
        BillingOptions options)
    {
        return new TenantPlanProvisioner(
            new TenantPlanStore(context),
            new PlanRepository(context),
            Microsoft.Extensions.Options.Options.Create(options),
            new FixedTimeProvider(Now));
    }

    [Fact]
    public async Task SeedPlansAsync_SeedsFreeLegacyAndPaidPlansWithExpectedAttributes()
    {
        using BillingDbContext context = CreateContext();
        BillingOptions options = new BillingOptions();

        await CreateSeeder(context, options).SeedPlansAsync(CancellationToken.None);

        List<Plan> plans = await context.Plans.OrderBy(plan => plan.Code).ToListAsync();
        plans.Should().HaveCount(3);

        Plan free = plans.Single(plan => plan.Code == PlanCodes.Free);
        free.Name.Should().Be("Бесплатный");
        free.Description.Should().Be("Ограниченный доступ для начинающих продавцов.");
        free.IsPublic.Should().BeTrue();
        free.Price.Should().Be(0m);
        free.BillingPeriodMonths.Should().Be(1);
        free.MaxConnections.Should().Be(1);
        free.MaxUsers.Should().Be(1);
        free.MaxSkus.Should().Be(10);
        free.MaxOrdersPerPeriod.Should().Be(200);
        free.MaxBackgroundJobsParallelism.Should().Be(1);

        Plan legacy = plans.Single(plan => plan.Code == PlanCodes.Legacy);
        legacy.Description.Should().Be("Условия, действовавшие до внедрения тарифов.");
        legacy.IsPublic.Should().BeFalse();
        legacy.Price.Should().Be(0m);
        legacy.MaxConnections.Should().BeNull();
        legacy.MaxUsers.Should().BeNull();
        legacy.MaxSkus.Should().BeNull();
        legacy.MaxOrdersPerPeriod.Should().BeNull();
        legacy.MaxBackgroundJobsParallelism.Should().Be(1);

        Plan paid = plans.Single(plan => plan.Code == "standard");
        paid.Name.Should().Be("Бизнес");
        paid.Description.Should().Be("Для растущей организации.");
        paid.IsPublic.Should().BeTrue();
        paid.Price.Should().Be(3500m);
        paid.BillingPeriodMonths.Should().Be(1);
        paid.MaxConnections.Should().Be(2);
        paid.MaxUsers.Should().Be(2);
        paid.MaxSkus.Should().Be(100);
        paid.MaxOrdersPerPeriod.Should().Be(10000);
        paid.MaxBackgroundJobsParallelism.Should().Be(1);
    }

    [Fact]
    public async Task SeedPlansAsync_Rerun_DoesNotDuplicateAndKeepsExistingPaidPlanTuning()
    {
        using BillingDbContext context = CreateContext();
        BillingOptions options = new BillingOptions();
        PlanCatalogSeeder seeder = CreateSeeder(context, options);
        await seeder.SeedPlansAsync(CancellationToken.None);

        Plan paid = await context.Plans.SingleAsync(plan => plan.Code == "standard");
        paid.Price = 4500m;
        paid.MaxUsers = 77;
        await context.SaveChangesAsync(CancellationToken.None);

        await seeder.SeedPlansAsync(CancellationToken.None);

        (await context.Plans.CountAsync()).Should().Be(3);
        Plan reloaded = await context.Plans.SingleAsync(plan => plan.Code == "standard");
        reloaded.Price.Should().Be(4500m);
        reloaded.MaxUsers.Should().Be(77);
    }

    [Fact]
    public async Task SeedPlansAsync_FixesWrongFreeAndLegacyFlagsOnExistingPlans()
    {
        using BillingDbContext context = CreateContext();
        BillingOptions options = new BillingOptions();
        context.Plans.AddRange(
            new Plan
            {
                Id = Guid.NewGuid(),
                Code = PlanCodes.Free,
                Name = "Бесплатный",
                IsPublic = false,
                Price = 5m,
                BillingPeriodMonths = 0,
                MaxBackgroundJobsParallelism = 1,
                CreatedAt = Now,
                UpdatedAt = Now,
            },
            new Plan
            {
                Id = Guid.NewGuid(),
                Code = PlanCodes.Legacy,
                Name = "Legacy",
                IsPublic = true,
                Price = 1m,
                BillingPeriodMonths = 1,
                MaxBackgroundJobsParallelism = 1,
                CreatedAt = Now,
                UpdatedAt = Now,
            });
        await context.SaveChangesAsync(CancellationToken.None);

        await CreateSeeder(context, options).SeedPlansAsync(CancellationToken.None);

        Plan free = await context.Plans.SingleAsync(plan => plan.Code == PlanCodes.Free);
        free.IsPublic.Should().BeTrue();
        free.Price.Should().Be(0m);
        free.BillingPeriodMonths.Should().Be(1);

        Plan legacy = await context.Plans.SingleAsync(plan => plan.Code == PlanCodes.Legacy);
        legacy.IsPublic.Should().BeFalse();
        legacy.Price.Should().Be(0m);
    }

    [Fact]
    public async Task SeedPlansAsync_SkipsDuplicateAndReservedPaidCodes()
    {
        using BillingDbContext context = CreateContext();
        BillingOptions options = new BillingOptions
        {
            PaidPlans = new List<BillingPlanSeedOptions>
            {
                new BillingPlanSeedOptions { Code = "standard", Name = "Первый", Price = 1000m },
                new BillingPlanSeedOptions { Code = "standard", Name = "Дубль", Price = 2000m },
                new BillingPlanSeedOptions { Code = PlanCodes.Free, Name = "Нельзя" },
                new BillingPlanSeedOptions { Code = PlanCodes.Legacy, Name = "Нельзя" },
                new BillingPlanSeedOptions { Code = "pro", Name = "Про", Price = 2990m },
            },
        };

        await CreateSeeder(context, options).SeedPlansAsync(CancellationToken.None);

        List<Plan> paidPlans = await context.Plans
            .Where(plan => plan.Code != PlanCodes.Free && plan.Code != PlanCodes.Legacy)
            .ToListAsync();
        paidPlans.Should().HaveCount(2);
        paidPlans.Single(plan => plan.Code == "standard").Name.Should().Be("Первый");
        paidPlans.Should().Contain(plan => plan.Code == "pro");
    }

    [Fact]
    public async Task SeedPlansAsync_FreeAndLegacyCodesEqual_ThrowsInvalidOperationException()
    {
        using BillingDbContext context = CreateContext();
        BillingOptions options = new BillingOptions();
        options.FreePlan.Code = "same";
        options.LegacyPlan.Code = "same";

        Func<Task> act = () => CreateSeeder(context, options).SeedPlansAsync(CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task AssignDefaultPlanAsync_CreatesUnlimitedFreeAssignment()
    {
        using BillingDbContext context = CreateContext();
        BillingOptions options = new BillingOptions();
        await CreateSeeder(context, options).SeedPlansAsync(CancellationToken.None);
        Guid tenantId = Guid.NewGuid();

        await CreateProvisioner(context, options).AssignDefaultPlanAsync(tenantId, CancellationToken.None);

        TenantPlanAssignment assignment = await context.TenantPlanAssignments
            .Include(item => item.Plan)
            .SingleAsync(item => item.TenantId == tenantId);
        assignment.Plan.Code.Should().Be(PlanCodes.Free);
        assignment.Source.Should().Be(PlanAssignmentSources.Default);
        assignment.Status.Should().Be(nameof(TenantSubscriptionStatus.Active));
        assignment.PeriodStart.Should().BeNull();
        assignment.PeriodEnd.Should().BeNull();
        assignment.AssignedAt.Should().Be(Now);
        assignment.UpdatedAt.Should().Be(Now);
    }

    [Fact]
    public async Task AssignDefaultPlanAsync_ExistingAssignment_DoesNotOverwrite()
    {
        using BillingDbContext context = CreateContext();
        BillingOptions options = new BillingOptions();
        await CreateSeeder(context, options).SeedPlansAsync(CancellationToken.None);
        Guid tenantId = Guid.NewGuid();
        TenantPlanProvisioner provisioner = CreateProvisioner(context, options);
        await provisioner.AssignDefaultPlanAsync(tenantId, CancellationToken.None);
        TenantPlanAssignment first = await context.TenantPlanAssignments
            .Include(item => item.Plan)
            .SingleAsync(item => item.TenantId == tenantId);
        DateTimeOffset originalAssignedAt = first.AssignedAt;

        await provisioner.AssignDefaultPlanAsync(tenantId, CancellationToken.None);

        List<TenantPlanAssignment> assignments = await context.TenantPlanAssignments
            .Include(item => item.Plan)
            .Where(item => item.TenantId == tenantId)
            .ToListAsync();
        assignments.Should().ContainSingle();
        assignments[0].AssignedAt.Should().Be(originalAssignedAt);
    }

    [Fact]
    public async Task AssignDefaultPlanAsync_FreePlanNotSeeded_ThrowsInvalidOperationException()
    {
        using BillingDbContext context = CreateContext();
        BillingOptions options = new BillingOptions();

        Func<Task> act = () => CreateProvisioner(context, options)
            .AssignDefaultPlanAsync(Guid.NewGuid(), CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage($"*'{options.FreePlan.Code}'*");
    }

    [Fact]
    public async Task AssignDefaultPlanAsync_EmptyTenant_ThrowsArgumentException()
    {
        using BillingDbContext context = CreateContext();
        BillingOptions options = new BillingOptions();

        Func<Task> act = () => CreateProvisioner(context, options)
            .AssignDefaultPlanAsync(Guid.Empty, CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentException>();
    }
}
