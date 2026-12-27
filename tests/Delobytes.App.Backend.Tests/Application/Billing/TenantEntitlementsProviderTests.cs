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
/// Tests for TenantEntitlementsProvider: free-plan fallback, assignment status and override merge.
/// </summary>
public sealed class TenantEntitlementsProviderTests
{
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero);

    private static BillingDbContext CreateContext(Guid? ambientTenantId, out string databaseName)
    {
        databaseName = "billing-provider-" + Guid.NewGuid().ToString("N");
        return CreateContext(ambientTenantId, databaseName);
    }

    private static BillingDbContext CreateContext(Guid? ambientTenantId, string databaseName)
    {
        Mock<ITenantContext> tenantContext = new Mock<ITenantContext>();
        tenantContext.SetupGet(context => context.TenantId).Returns(ambientTenantId);

        DbContextOptions<BillingDbContext> options = new DbContextOptionsBuilder<BillingDbContext>()
            .UseInMemoryDatabase(databaseName)
            .Options;

        return new BillingDbContext(options, tenantContext.Object);
    }

    private static ITenantContext TenantContext(Guid? tenantId)
    {
        Mock<ITenantContext> tenantContext = new Mock<ITenantContext>();
        tenantContext.SetupGet(context => context.TenantId).Returns(tenantId);
        return tenantContext.Object;
    }

    private static TenantEntitlementsProvider BuildProvider(
        BillingDbContext context,
        Guid? ambientTenantId,
        BillingOptions options)
    {
        return new TenantEntitlementsProvider(
            TenantContext(ambientTenantId),
            new TenantPlanStore(context),
            new PlanRepository(context),
            Microsoft.Extensions.Options.Options.Create(options),
            new FixedTimeProvider(Now));
    }

    private static async Task SeedAsync(BillingDbContext context, BillingOptions options)
    {
        PlanCatalogSeeder seeder = new PlanCatalogSeeder(
            context,
            Microsoft.Extensions.Options.Options.Create(options),
            new FixedTimeProvider(Now));
        await seeder.SeedPlansAsync(CancellationToken.None);
    }

    [Fact]
    public async Task GetAsync_WhenNoAssignmentExists_ReturnsSeededFreePlan()
    {
        Guid tenantId = Guid.NewGuid();
        BillingOptions options = new BillingOptions();
        using BillingDbContext context = CreateContext(tenantId, out _);
        await SeedAsync(context, options);

        TenantEntitlementsProvider provider = BuildProvider(context, tenantId, options);

        TenantEntitlements entitlements = await provider.GetAsync(CancellationToken.None);

        entitlements.TenantId.Should().Be(tenantId);
        entitlements.PlanCode.Should().Be(options.FreePlan.Code);
        entitlements.PlanName.Should().Be(options.FreePlan.Name);
        entitlements.PlanIsPublic.Should().BeTrue();
        entitlements.PlanPrice.Should().Be(0m);
        entitlements.Status.Should().Be(TenantSubscriptionStatus.Active);
        entitlements.HasServiceAccess.Should().BeTrue();
        entitlements.AssignmentSource.Should().Be(PlanAssignmentSources.Default);
        entitlements.MaxConnections.Should().Be(options.FreePlan.MaxConnections);
        entitlements.MaxUsers.Should().Be(options.FreePlan.MaxUsers);
        entitlements.MaxSkus.Should().Be(options.FreePlan.MaxSkus);
        entitlements.MaxOrdersPerPeriod.Should().Be(options.FreePlan.MaxOrdersPerPeriod);
        entitlements.MaxBackgroundJobsParallelism.Should().Be(options.FreePlan.MaxBackgroundJobsParallelism);
    }

    [Fact]
    public async Task GetAsync_WhenLegacyAssignmentHasOverride_MergesOverrideOverPlan()
    {
        Guid tenantId = Guid.NewGuid();
        BillingOptions options = new BillingOptions();
        using BillingDbContext context = CreateContext(tenantId, out _);
        await SeedAsync(context, options);

        Plan legacyPlan = await context.Plans.SingleAsync(plan => plan.Code == options.LegacyPlan.Code);
        DateTimeOffset assignedAt = Now.AddDays(-1);

        context.TenantPlanAssignments.Add(new TenantPlanAssignment
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            PlanId = legacyPlan.Id,
            Source = PlanAssignmentSources.Legacy,
            AssignedAt = assignedAt,
            UpdatedAt = assignedAt,
            Status = TenantSubscriptionStatus.Active.ToString(),
        });
        context.TenantEntitlementOverrides.Add(new TenantEntitlementOverride
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            MaxUsers = 3,
            MaxSkus = 55,
            MaxBackgroundJobsParallelism = 4,
            Reason = "legacy test",
            CreatedAt = Now,
            UpdatedAt = Now,
        });
        await context.SaveChangesAsync(CancellationToken.None);

        TenantEntitlementsProvider provider = BuildProvider(context, tenantId, options);

        TenantEntitlements entitlements = await provider.GetAsync(CancellationToken.None);

        entitlements.PlanCode.Should().Be(options.LegacyPlan.Code);
        entitlements.PlanIsPublic.Should().BeFalse();
        entitlements.Status.Should().Be(TenantSubscriptionStatus.Active);
        entitlements.HasServiceAccess.Should().BeTrue();
        entitlements.AssignmentSource.Should().Be(PlanAssignmentSources.Legacy);
        entitlements.AssignedAt.Should().Be(assignedAt);
        entitlements.MaxConnections.Should().BeNull();
        entitlements.MaxUsers.Should().Be(3);
        entitlements.MaxSkus.Should().Be(55);
        entitlements.MaxOrdersPerPeriod.Should().BeNull();
        entitlements.MaxBackgroundJobsParallelism.Should().Be(4);
    }

    [Fact]
    public async Task GetAsync_PaidAssignmentWithEndedPeriod_ReturnsExpiredAndNoAccess()
    {
        Guid tenantId = Guid.NewGuid();
        BillingOptions options = new BillingOptions();
        using BillingDbContext context = CreateContext(tenantId, out _);
        await SeedAsync(context, options);

        Plan paidPlan = await context.Plans.SingleAsync(plan => plan.Code == "standard");
        context.TenantPlanAssignments.Add(new TenantPlanAssignment
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            PlanId = paidPlan.Id,
            Source = PlanAssignmentSources.Paid,
            AssignedAt = Now.AddMonths(-2),
            UpdatedAt = Now.AddMonths(-2),
            Status = TenantSubscriptionStatus.Active.ToString(),
            PeriodStart = Now.AddMonths(-2),
            PeriodEnd = Now.AddDays(-1),
        });
        await context.SaveChangesAsync(CancellationToken.None);

        TenantEntitlements entitlements = await BuildProvider(context, tenantId, options)
            .GetAsync(CancellationToken.None);

        entitlements.PlanCode.Should().Be("standard");
        entitlements.Status.Should().Be(TenantSubscriptionStatus.Expired);
        entitlements.HasServiceAccess.Should().BeFalse();
        entitlements.PeriodEnd.Should().Be(Now.AddDays(-1));
    }

    [Fact]
    public async Task GetForTenantAsync_WithExplicitTenant_IgnoresAmbientTenant()
    {
        Guid ambientTenantId = Guid.NewGuid();
        Guid requestedTenantId = Guid.NewGuid();
        BillingOptions options = new BillingOptions();
        using BillingDbContext context = CreateContext(ambientTenantId, out _);
        await SeedAsync(context, options);

        Plan freePlan = await context.Plans.SingleAsync(plan => plan.Code == options.FreePlan.Code);
        Plan legacyPlan = await context.Plans.SingleAsync(plan => plan.Code == options.LegacyPlan.Code);

        context.TenantPlanAssignments.AddRange(
            new TenantPlanAssignment
            {
                Id = Guid.NewGuid(),
                TenantId = ambientTenantId,
                PlanId = freePlan.Id,
                Source = PlanAssignmentSources.Default,
                AssignedAt = Now,
                UpdatedAt = Now,
                Status = TenantSubscriptionStatus.Active.ToString(),
            },
            new TenantPlanAssignment
            {
                Id = Guid.NewGuid(),
                TenantId = requestedTenantId,
                PlanId = legacyPlan.Id,
                Source = PlanAssignmentSources.Legacy,
                AssignedAt = Now,
                UpdatedAt = Now,
                Status = TenantSubscriptionStatus.Active.ToString(),
            });
        await context.SaveChangesAsync(CancellationToken.None);

        TenantEntitlementsProvider provider = BuildProvider(context, ambientTenantId, options);

        TenantEntitlements entitlements =
            await provider.GetForTenantAsync(requestedTenantId, CancellationToken.None);

        entitlements.TenantId.Should().Be(requestedTenantId);
        entitlements.PlanCode.Should().Be(options.LegacyPlan.Code);
        entitlements.AssignmentSource.Should().Be(PlanAssignmentSources.Legacy);
    }

    [Fact]
    public async Task GetAsync_WithoutSeededFreePlan_ThrowsInvalidOperationException()
    {
        Guid tenantId = Guid.NewGuid();
        BillingOptions options = new BillingOptions();
        using BillingDbContext context = CreateContext(tenantId, out _);
        TenantEntitlementsProvider provider = BuildProvider(context, tenantId, options);

        Func<Task> act = () => provider.GetAsync(CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage($"*'{options.FreePlan.Code}'*");
    }

    [Fact]
    public async Task GetAsync_WithoutAmbientTenant_ThrowsUnauthorizedAccessException()
    {
        BillingOptions options = new BillingOptions();
        using BillingDbContext context = CreateContext(null, out _);
        TenantEntitlementsProvider provider = BuildProvider(context, null, options);

        Func<Task> act = () => provider.GetAsync(CancellationToken.None);

        await act.Should().ThrowAsync<UnauthorizedAccessException>();
    }
}
