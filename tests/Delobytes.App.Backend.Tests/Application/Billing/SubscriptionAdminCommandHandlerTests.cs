using Delobytes.App.Backend.Billing.Application.Commands;
using Delobytes.App.Backend.Billing.Application.Interfaces;
using Delobytes.App.Backend.Billing.Application.Models;
using Delobytes.App.Backend.Billing.Contracts.Errors;
using Delobytes.App.Backend.Billing.Domain;
using Delobytes.App.Backend.Billing.Domain.Entities;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Identity;
using Delobytes.App.Backend.Contracts.Tenancy;
using Delobytes.Testing;
using FluentAssertions;
using Moq;

namespace Delobytes.App.Backend.Tests.Application.Billing;

/// <summary>
/// Tests for back-office subscription commands: suspend, resume and entitlement overrides.
/// </summary>
public sealed class SubscriptionAdminCommandHandlerTests
{
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid TenantId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private readonly Mock<ITenantPlanStore> _planStore = new();
    private readonly Mock<IBillingAuditRepository> _auditRepository = new();
    private BillingAuditLog? _savedAudit;

    public SubscriptionAdminCommandHandlerTests()
    {
        _planStore
            .Setup(store => store.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);
        _auditRepository
            .Setup(repository => repository.Add(It.IsAny<BillingAuditLog>()))
            .Callback<BillingAuditLog>(log => _savedAudit = log);
    }

    private static TenantPlanAssignment BuildAssignment(
        string status = nameof(TenantSubscriptionStatus.Active),
        DateTimeOffset? periodEnd = null)
    {
        return new TenantPlanAssignment
        {
            Id = Guid.NewGuid(),
            TenantId = TenantId,
            PlanId = Guid.NewGuid(),
            Plan = new Plan
            {
                Id = Guid.NewGuid(),
                Code = "standard",
                Name = "Бизнес",
                IsPublic = true,
                Price = 3500m,
                BillingPeriodMonths = 1,
                CreatedAt = Now,
                UpdatedAt = Now,
            },
            Source = PlanAssignmentSources.Paid,
            AssignedAt = Now.AddDays(-5),
            UpdatedAt = Now.AddDays(-5),
            Status = status,
            PeriodEnd = periodEnd,
        };
    }

    private SuspendSubscriptionCommandHandler BuildSuspendHandler()
    {
        return new SuspendSubscriptionCommandHandler(
            _planStore.Object,
            _auditRepository.Object,
            new FixedTimeProvider(Now));
    }

    private ResumeSubscriptionCommandHandler BuildResumeHandler()
    {
        return new ResumeSubscriptionCommandHandler(
            _planStore.Object,
            _auditRepository.Object,
            new FixedTimeProvider(Now));
    }

    private SetEntitlementOverrideCommandHandler BuildOverrideHandler()
    {
        return new SetEntitlementOverrideCommandHandler(
            _planStore.Object,
            _auditRepository.Object,
            new FixedTimeProvider(Now));
    }

    [Fact]
    public async Task Suspend_ActiveSubscription_SetsSuspendedAndAudits()
    {
        TenantPlanAssignment assignment = BuildAssignment(periodEnd: Now.AddDays(20));
        _planStore
            .Setup(store => store.FindAssignmentAsync(TenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(assignment);

        AdminSubscriptionResponse response = await BuildSuspendHandler().Handle(
            new SuspendSubscriptionCommand { TenantId = TenantId, Actor = "ops", Reason = "неоплата" },
            CancellationToken.None);

        assignment.Status.Should().Be(nameof(TenantSubscriptionStatus.Suspended));
        assignment.UpdatedAt.Should().Be(Now);
        response.Status.Should().Be(nameof(TenantSubscriptionStatus.Suspended));
        _savedAudit!.Action.Should().Be("subscription.suspended");
        _savedAudit.ActorType.Should().Be("BackOffice");
        _savedAudit.Actor.Should().Be("ops");
        _planStore.Verify(store => store.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Suspend_AlreadySuspended_ReturnsWithoutAuditOrSave()
    {
        TenantPlanAssignment assignment = BuildAssignment(nameof(TenantSubscriptionStatus.Suspended));
        _planStore
            .Setup(store => store.FindAssignmentAsync(TenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(assignment);

        AdminSubscriptionResponse response = await BuildSuspendHandler().Handle(
            new SuspendSubscriptionCommand { TenantId = TenantId, Actor = "ops", Reason = "повтор" },
            CancellationToken.None);

        response.Status.Should().Be(nameof(TenantSubscriptionStatus.Suspended));
        _auditRepository.Verify(repository => repository.Add(It.IsAny<BillingAuditLog>()), Times.Never);
        _planStore.Verify(store => store.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("", "reason")]
    [InlineData("ops", "")]
    public async Task Suspend_MissingActorOrReason_ThrowsValidationFailed(string actor, string reason)
    {
        Func<Task> act = () => BuildSuspendHandler().Handle(
            new SuspendSubscriptionCommand { TenantId = TenantId, Actor = actor, Reason = reason },
            CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(ErrorCodes.Common.ValidationFailed);
    }

    [Fact]
    public async Task Suspend_SubscriptionMissing_ThrowsSubscriptionNotFound()
    {
        _planStore
            .Setup(store => store.FindAssignmentAsync(TenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((TenantPlanAssignment?)null);

        Func<Task> act = () => BuildSuspendHandler().Handle(
            new SuspendSubscriptionCommand { TenantId = TenantId, Actor = "ops", Reason = "reason" },
            CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(BillingErrorCodes.SubscriptionNotFound);
    }

    [Fact]
    public async Task Resume_SuspendedUnlimitedPlan_RestoresActive()
    {
        TenantPlanAssignment assignment = BuildAssignment(nameof(TenantSubscriptionStatus.Suspended));
        _planStore
            .Setup(store => store.FindAssignmentAsync(TenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(assignment);

        AdminSubscriptionResponse response = await BuildResumeHandler().Handle(
            new ResumeSubscriptionCommand { TenantId = TenantId, Actor = "ops" },
            CancellationToken.None);

        assignment.Status.Should().Be(nameof(TenantSubscriptionStatus.Active));
        response.Status.Should().Be(nameof(TenantSubscriptionStatus.Active));
        _savedAudit!.Action.Should().Be("subscription.resumed");
    }

    [Fact]
    public async Task Resume_SuspendedPaidPeriodStillActive_RestoresActive()
    {
        TenantPlanAssignment assignment = BuildAssignment(
            nameof(TenantSubscriptionStatus.Suspended),
            periodEnd: Now.AddDays(10));
        _planStore
            .Setup(store => store.FindAssignmentAsync(TenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(assignment);

        AdminSubscriptionResponse response = await BuildResumeHandler().Handle(
            new ResumeSubscriptionCommand { TenantId = TenantId, Actor = "ops" },
            CancellationToken.None);

        assignment.Status.Should().Be(nameof(TenantSubscriptionStatus.Active));
        response.Status.Should().Be(nameof(TenantSubscriptionStatus.Active));
    }

    [Fact]
    public async Task Resume_NotSuspended_ThrowsSubscriptionNotSuspended()
    {
        _planStore
            .Setup(store => store.FindAssignmentAsync(TenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildAssignment(periodEnd: Now.AddDays(10)));

        Func<Task> act = () => BuildResumeHandler().Handle(
            new ResumeSubscriptionCommand { TenantId = TenantId, Actor = "ops" },
            CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(BillingErrorCodes.SubscriptionNotSuspended);
    }

    [Fact]
    public async Task Resume_NoActivePeriod_ThrowsSubscriptionHasNoActivePeriod()
    {
        _planStore
            .Setup(store => store.FindAssignmentAsync(TenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildAssignment(
                nameof(TenantSubscriptionStatus.Suspended),
                periodEnd: Now));

        Func<Task> act = () => BuildResumeHandler().Handle(
            new ResumeSubscriptionCommand { TenantId = TenantId, Actor = "ops" },
            CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(BillingErrorCodes.SubscriptionHasNoActivePeriod);
    }

    [Fact]
    public async Task Resume_MissingActor_ThrowsValidationFailed()
    {
        Func<Task> act = () => BuildResumeHandler().Handle(
            new ResumeSubscriptionCommand { TenantId = TenantId, Actor = "" },
            CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(ErrorCodes.Common.ValidationFailed);
    }

    [Fact]
    public async Task Override_NoExistingOverride_CreatesOverrideAndAudits()
    {
        TenantPlanAssignment assignment = BuildAssignment(periodEnd: Now.AddDays(10));
        _planStore
            .Setup(store => store.FindAssignmentAsync(TenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(assignment);
        _planStore
            .Setup(store => store.FindOverrideAsync(TenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((TenantEntitlementOverride?)null);
        TenantEntitlementOverride? added = null;
        _planStore
            .Setup(store => store.AddOverride(It.IsAny<TenantEntitlementOverride>()))
            .Callback<TenantEntitlementOverride>(item => added = item);

        await BuildOverrideHandler().Handle(
            new SetEntitlementOverrideCommand
            {
                TenantId = TenantId,
                MaxConnections = 50,
                MaxUsers = 25,
                MaxSkus = 1000,
                MaxOrdersPerPeriod = 10000,
                MaxBackgroundJobsParallelism = 5,
                Reason = "индивидуальные условия",
                Actor = "ops",
            },
            CancellationToken.None);

        added.Should().NotBeNull();
        added!.TenantId.Should().Be(TenantId);
        added.MaxConnections.Should().Be(50);
        added.MaxUsers.Should().Be(25);
        added.MaxSkus.Should().Be(1000);
        added.MaxOrdersPerPeriod.Should().Be(10000);
        added.MaxBackgroundJobsParallelism.Should().Be(5);
        added.Reason.Should().Be("индивидуальные условия");
        added.CreatedAt.Should().Be(Now);
        added.UpdatedAt.Should().Be(Now);
        _savedAudit!.Action.Should().Be("entitlement_override.updated");
        _planStore.Verify(store => store.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Override_ExistingOverride_UpdatesValuesWithoutAddingNew()
    {
        TenantPlanAssignment assignment = BuildAssignment(periodEnd: Now.AddDays(10));
        TenantEntitlementOverride existing = new TenantEntitlementOverride
        {
            Id = Guid.NewGuid(),
            TenantId = TenantId,
            MaxUsers = 5,
            Reason = "old",
            CreatedAt = Now.AddDays(-10),
            UpdatedAt = Now.AddDays(-10),
        };
        _planStore
            .Setup(store => store.FindAssignmentAsync(TenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(assignment);
        _planStore
            .Setup(store => store.FindOverrideAsync(TenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existing);

        await BuildOverrideHandler().Handle(
            new SetEntitlementOverrideCommand
            {
                TenantId = TenantId,
                MaxUsers = 15,
                Reason = "new",
                Actor = "ops",
            },
            CancellationToken.None);

        existing.MaxUsers.Should().Be(15);
        existing.MaxConnections.Should().BeNull();
        existing.Reason.Should().Be("new");
        existing.CreatedAt.Should().Be(Now.AddDays(-10));
        existing.UpdatedAt.Should().Be(Now);
        _planStore.Verify(store => store.AddOverride(It.IsAny<TenantEntitlementOverride>()), Times.Never);
    }

    [Theory]
    [InlineData("", "reason")]
    [InlineData("ops", " ")]
    public async Task Override_MissingActorOrReason_ThrowsValidationFailed(string actor, string reason)
    {
        Func<Task> act = () => BuildOverrideHandler().Handle(
            new SetEntitlementOverrideCommand
            {
                TenantId = TenantId,
                Actor = actor,
                Reason = reason,
            },
            CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(ErrorCodes.Common.ValidationFailed);
    }
}
