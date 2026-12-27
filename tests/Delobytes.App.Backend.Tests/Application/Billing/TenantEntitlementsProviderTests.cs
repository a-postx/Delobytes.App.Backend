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
/// Tests for TenantEntitlementsProvider: plan lookup, tenant-scoped assignment and override merge.
/// </summary>
public sealed class TenantEntitlementsProviderTests
{
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero);

    private static BillingOptions CreateOptions()
    {
        return new BillingOptions
        {
            DefaultPlanCode = PlanCodes.Default,
            DefaultPlanName = "Пробный",
            DefaultPlanMaxConnections = 12,
            DefaultPlanMaxUsers = 34,
            DefaultPlanMaxSkus = 5600,
            DefaultPlanMaxOrdersPerPeriod = 78000,
            DefaultPlanMaxBackgroundJobsParallelism = 2,
        };
    }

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
            Microsoft.Extensions.Options.Options.Create(options));
    }

    [Fact]
    public async Task GetAsync_WhenNoAssignmentExists_ReturnsSeededDefaultPlan()
    {
        Guid tenantId = Guid.NewGuid();
        BillingOptions options = CreateOptions();
        using BillingDbContext context = CreateContext(tenantId, out _);
        PlanCatalogSeeder seeder = new PlanCatalogSeeder(
            context,
            Microsoft.Extensions.Options.Options.Create(options),
            new FixedTimeProvider(Now));
        await seeder.SeedPlansAsync(CancellationToken.None);

        TenantEntitlementsProvider provider = BuildProvider(context, tenantId, options);

        TenantEntitlements entitlements = await provider.GetAsync(CancellationToken.None);

        entitlements.TenantId.Should().Be(tenantId);
        entitlements.PlanCode.Should().Be(options.DefaultPlanCode);
        entitlements.PlanName.Should().Be(options.DefaultPlanName);
        entitlements.PlanIsPublic.Should().BeTrue();
        entitlements.AssignmentSource.Should().Be(PlanAssignmentSources.Default);
        entitlements.MaxConnections.Should().Be(options.DefaultPlanMaxConnections);
        entitlements.MaxUsers.Should().Be(options.DefaultPlanMaxUsers);
        entitlements.MaxSkus.Should().Be(options.DefaultPlanMaxSkus);
        entitlements.MaxOrdersPerPeriod.Should().Be(options.DefaultPlanMaxOrdersPerPeriod);
        entitlements.MaxBackgroundJobsParallelism.Should().Be(options.DefaultPlanMaxBackgroundJobsParallelism);
    }

    [Fact]
    public async Task GetAsync_WhenLegacyAssignmentHasOverride_MergesOverrideOverPlan()
    {
        Guid tenantId = Guid.NewGuid();
        BillingOptions options = CreateOptions();
        using BillingDbContext context = CreateContext(tenantId, out _);
        PlanCatalogSeeder seeder = new PlanCatalogSeeder(
            context,
            Microsoft.Extensions.Options.Options.Create(options),
            new FixedTimeProvider(Now));
        await seeder.SeedPlansAsync(CancellationToken.None);

        Plan legacyPlan = await context.Plans.SingleAsync(plan => plan.Code == options.LegacyPlanCode);
        DateTimeOffset assignedAt = Now.AddDays(-1);

        context.TenantPlanAssignments.Add(new TenantPlanAssignment
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            PlanId = legacyPlan.Id,
            Source = PlanAssignmentSources.Legacy,
            AssignedAt = assignedAt,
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

        entitlements.PlanCode.Should().Be(options.LegacyPlanCode);
        entitlements.PlanIsPublic.Should().BeFalse();
        entitlements.AssignmentSource.Should().Be(PlanAssignmentSources.Legacy);
        entitlements.AssignedAt.Should().Be(assignedAt);
        entitlements.MaxConnections.Should().BeNull();
        entitlements.MaxUsers.Should().Be(3);
        entitlements.MaxSkus.Should().Be(55);
        entitlements.MaxOrdersPerPeriod.Should().BeNull();
        entitlements.MaxBackgroundJobsParallelism.Should().Be(4);
    }

    [Fact]
    public async Task GetForTenantAsync_WithExplicitTenant_IgnoresAmbientTenant()
    {
        Guid ambientTenantId = Guid.NewGuid();
        Guid requestedTenantId = Guid.NewGuid();
        BillingOptions options = CreateOptions();
        using BillingDbContext context = CreateContext(ambientTenantId, out _);
        PlanCatalogSeeder seeder = new PlanCatalogSeeder(
            context,
            Microsoft.Extensions.Options.Options.Create(options),
            new FixedTimeProvider(Now));
        await seeder.SeedPlansAsync(CancellationToken.None);

        Plan defaultPlan = await context.Plans.SingleAsync(plan => plan.Code == options.DefaultPlanCode);
        Plan legacyPlan = await context.Plans.SingleAsync(plan => plan.Code == options.LegacyPlanCode);

        context.TenantPlanAssignments.AddRange(
            new TenantPlanAssignment
            {
                Id = Guid.NewGuid(),
                TenantId = ambientTenantId,
                PlanId = defaultPlan.Id,
                Source = PlanAssignmentSources.Default,
                AssignedAt = Now,
            },
            new TenantPlanAssignment
            {
                Id = Guid.NewGuid(),
                TenantId = requestedTenantId,
                PlanId = legacyPlan.Id,
                Source = PlanAssignmentSources.Legacy,
                AssignedAt = Now,
            });
        await context.SaveChangesAsync(CancellationToken.None);

        TenantEntitlementsProvider provider = BuildProvider(context, ambientTenantId, options);

        TenantEntitlements entitlements =
            await provider.GetForTenantAsync(requestedTenantId, CancellationToken.None);

        entitlements.TenantId.Should().Be(requestedTenantId);
        entitlements.PlanCode.Should().Be(options.LegacyPlanCode);
        entitlements.AssignmentSource.Should().Be(PlanAssignmentSources.Legacy);
    }

    [Fact]
    public async Task GetAsync_WithoutSeededDefaultPlan_ThrowsInvalidOperationException()
    {
        Guid tenantId = Guid.NewGuid();
        BillingOptions options = CreateOptions();
        using BillingDbContext context = CreateContext(tenantId, out _);
        TenantEntitlementsProvider provider = BuildProvider(context, tenantId, options);

        Func<Task> act = () => provider.GetAsync(CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage($"*'{options.DefaultPlanCode}'*");
    }

    [Fact]
    public async Task GetAsync_WithoutAmbientTenant_ThrowsUnauthorizedAccessException()
    {
        BillingOptions options = CreateOptions();
        using BillingDbContext context = CreateContext(null, out _);
        TenantEntitlementsProvider provider = BuildProvider(context, null, options);

        Func<Task> act = () => provider.GetAsync(CancellationToken.None);

        await act.Should().ThrowAsync<UnauthorizedAccessException>();
    }
}
