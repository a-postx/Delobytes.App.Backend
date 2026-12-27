using Delobytes.App.Backend.Billing.Application.Commands;
using Delobytes.App.Backend.Billing.Application.Interfaces;
using Delobytes.App.Backend.Billing.Application.Models;
using Delobytes.App.Backend.Billing.Contracts.Errors;
using Delobytes.App.Backend.Billing.Domain;
using Delobytes.App.Backend.Billing.Domain.Entities;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Identity;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Contracts.Tenancy;
using Delobytes.Testing;
using FluentAssertions;
using Moq;

namespace Delobytes.App.Backend.Tests.Application.Billing;

/// <summary>
/// Tests for invoice cancellation and payment confirmation lifecycle.
/// </summary>
public sealed class InvoiceLifecycleCommandHandlerTests
{
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid TenantId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid InvoiceId = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid PlanId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    private readonly Mock<ITenantContext> _tenantContext = new();
    private readonly Mock<IUserContext> _userContext = new();
    private readonly Mock<IInvoiceRepository> _invoiceRepository = new();
    private readonly Mock<ITenantPlanStore> _planStore = new();
    private readonly Mock<IPlanRepository> _planRepository = new();
    private readonly Mock<IBillingAuditRepository> _auditRepository = new();
    private BillingAuditLog? _savedAudit;

    public InvoiceLifecycleCommandHandlerTests()
    {
        _tenantContext.SetupGet(context => context.TenantId).Returns(TenantId);
        _userContext.SetupGet(context => context.UserId).Returns(Guid.NewGuid());
        _invoiceRepository
            .Setup(repository => repository.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);
        _planStore
            .Setup(store => store.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);
        _auditRepository
            .Setup(repository => repository.Add(It.IsAny<BillingAuditLog>()))
            .Callback<BillingAuditLog>(log => _savedAudit = log);
    }

    private static Plan BuildPlan(int periodMonths = 1)
    {
        return new Plan
        {
            Id = PlanId,
            Code = "standard",
            Name = "Бизнес",
            IsPublic = true,
            Price = 9900m,
            Currency = "RUB",
            BillingPeriodMonths = periodMonths,
            MaxBackgroundJobsParallelism = 2,
            CreatedAt = Now,
            UpdatedAt = Now,
        };
    }

    private static Invoice BuildInvoice(string status = InvoiceStatuses.Issued)
    {
        return new Invoice
        {
            Id = InvoiceId,
            TenantId = TenantId,
            PlanId = PlanId,
            Number = "СЧ-2026-00001",
            Status = status,
            PlanCode = "standard",
            PlanName = "Бизнес",
            PeriodMonths = 1,
            UnitPrice = 9900m,
            Amount = 9900m,
            VatRatePercent = 20,
            VatAmount = 1650m,
            Currency = "RUB",
            BuyerSnapshotJson = "{}",
            SellerSnapshotJson = "{}",
            IssuedAt = Now.AddDays(-1),
            DueAt = Now.AddDays(6),
            CreatedAt = Now.AddDays(-1),
            UpdatedAt = Now.AddDays(-1),
        };
    }

    private static TenantPlanAssignment BuildAssignment(string status, DateTimeOffset? periodEnd = null)
    {
        return new TenantPlanAssignment
        {
            Id = Guid.NewGuid(),
            TenantId = TenantId,
            PlanId = PlanId,
            Plan = BuildPlan(),
            Source = PlanAssignmentSources.Default,
            AssignedAt = Now.AddDays(-2),
            UpdatedAt = Now.AddDays(-2),
            Status = status,
            PeriodEnd = periodEnd,
        };
    }

    private CancelInvoiceCommandHandler BuildCancelHandler()
    {
        return new CancelInvoiceCommandHandler(
            _tenantContext.Object,
            _userContext.Object,
            _invoiceRepository.Object,
            _auditRepository.Object,
            new FixedTimeProvider(Now));
    }

    private ConfirmInvoicePaymentCommandHandler BuildConfirmHandler()
    {
        return new ConfirmInvoicePaymentCommandHandler(
            _invoiceRepository.Object,
            _planStore.Object,
            _planRepository.Object,
            _auditRepository.Object,
            new FixedTimeProvider(Now));
    }

    [Fact]
    public async Task Cancel_IssuedInvoiceOfTenant_CancelsWithTimestampAndAudit()
    {
        Invoice invoice = BuildInvoice();
        _invoiceRepository
            .Setup(repository => repository.FindByIdForTenantAsync(InvoiceId, TenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoice);

        InvoiceResponse response = await BuildCancelHandler().Handle(
            new CancelInvoiceCommand { InvoiceId = InvoiceId },
            CancellationToken.None);

        invoice.Status.Should().Be(InvoiceStatuses.Canceled);
        invoice.CanceledAt.Should().Be(Now);
        invoice.UpdatedAt.Should().Be(Now);
        response.Status.Should().Be(InvoiceStatuses.Canceled);
        _savedAudit!.Action.Should().Be("invoice.canceled");
        _savedAudit.TenantId.Should().Be(TenantId);
        _invoiceRepository.Verify(
            repository => repository.SaveChangesAsync(It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Cancel_InvoiceOfAnotherTenantOrMissing_ThrowsInvoiceNotFound()
    {
        _invoiceRepository
            .Setup(repository => repository.FindByIdForTenantAsync(InvoiceId, TenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Invoice?)null);

        Func<Task> act = () => BuildCancelHandler().Handle(
            new CancelInvoiceCommand { InvoiceId = InvoiceId },
            CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(BillingErrorCodes.InvoiceNotFound);
    }

    [Fact]
    public async Task Cancel_PaidInvoice_ThrowsInvoiceNotCancelable()
    {
        _invoiceRepository
            .Setup(repository => repository.FindByIdForTenantAsync(InvoiceId, TenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildInvoice(InvoiceStatuses.Paid));

        Func<Task> act = () => BuildCancelHandler().Handle(
            new CancelInvoiceCommand { InvoiceId = InvoiceId },
            CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(BillingErrorCodes.InvoiceNotCancelable);
    }

    [Fact]
    public async Task Cancel_AlreadyCanceledInvoice_ThrowsInvoiceAlreadyCanceled()
    {
        _invoiceRepository
            .Setup(repository => repository.FindByIdForTenantAsync(InvoiceId, TenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildInvoice(InvoiceStatuses.Canceled));

        Func<Task> act = () => BuildCancelHandler().Handle(
            new CancelInvoiceCommand { InvoiceId = InvoiceId },
            CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(BillingErrorCodes.InvoiceAlreadyCanceled);
    }

    [Fact]
    public async Task Cancel_WithoutTenant_ThrowsUnauthorizedAccessException()
    {
        _tenantContext.SetupGet(context => context.TenantId).Returns((Guid?)null);

        Func<Task> act = () => BuildCancelHandler().Handle(
            new CancelInvoiceCommand { InvoiceId = InvoiceId },
            CancellationToken.None);

        await act.Should().ThrowAsync<UnauthorizedAccessException>();
    }

    [Fact]
    public async Task ConfirmPayment_IssuedInvoice_ActivatesSubscriptionAndRecordsAudit()
    {
        Invoice invoice = BuildInvoice();
        Plan plan = BuildPlan();
        TenantPlanAssignment assignment = BuildAssignment(nameof(TenantSubscriptionStatus.Active));

        _invoiceRepository
            .Setup(repository => repository.FindByIdAsync(InvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoice);
        _planStore
            .Setup(store => store.FindAssignmentAsync(TenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(assignment);
        _planRepository
            .Setup(repository => repository.FindByIdAsync(PlanId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(plan);

        InvoiceResponse response = await BuildConfirmHandler().Handle(
            new ConfirmInvoicePaymentCommand { InvoiceId = InvoiceId, Actor = " accountant ", Comment = "п/п №1" },
            CancellationToken.None);

        invoice.Status.Should().Be(InvoiceStatuses.Paid);
        invoice.PaidAt.Should().Be(Now);
        invoice.Actor.Should().Be("accountant");
        invoice.Comment.Should().Be("п/п №1");
        response.Status.Should().Be(InvoiceStatuses.Paid);

        assignment.PlanId.Should().Be(PlanId);
        assignment.Source.Should().Be(PlanAssignmentSources.Paid);
        assignment.Status.Should().Be(nameof(TenantSubscriptionStatus.Active));
        assignment.PeriodStart.Should().Be(Now);
        assignment.PeriodEnd.Should().Be(Now.AddMonths(1));

        _savedAudit!.Action.Should().Be("invoice.payment_confirmed");
        _savedAudit.ActorType.Should().Be("BackOffice");
        _savedAudit.Actor.Should().Be("accountant");
        _invoiceRepository.Verify(
            repository => repository.SaveChangesAsync(It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ConfirmPayment_ActiveSubscription_ExtendsFromExistingPeriodEnd()
    {
        DateTimeOffset existingEnd = Now.AddDays(10);
        Invoice invoice = BuildInvoice();
        Plan plan = BuildPlan(periodMonths: 2);
        TenantPlanAssignment assignment = BuildAssignment(
            nameof(TenantSubscriptionStatus.Active),
            periodEnd: existingEnd);

        _invoiceRepository
            .Setup(repository => repository.FindByIdAsync(InvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoice);
        _planStore
            .Setup(store => store.FindAssignmentAsync(TenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(assignment);
        _planRepository
            .Setup(repository => repository.FindByIdAsync(PlanId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(plan);

        await BuildConfirmHandler().Handle(
            new ConfirmInvoicePaymentCommand { InvoiceId = InvoiceId, Actor = "accountant" },
            CancellationToken.None);

        assignment.PeriodStart.Should().Be(existingEnd);
        assignment.PeriodEnd.Should().Be(existingEnd.AddMonths(2));
    }

    [Fact]
    public async Task ConfirmPayment_AlreadyPaid_ReturnsInvoiceWithoutNewAuditOrSave()
    {
        Invoice invoice = BuildInvoice(InvoiceStatuses.Paid);
        invoice.PaidAt = Now.AddHours(-1);
        _invoiceRepository
            .Setup(repository => repository.FindByIdAsync(InvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoice);

        InvoiceResponse response = await BuildConfirmHandler().Handle(
            new ConfirmInvoicePaymentCommand { InvoiceId = InvoiceId, Actor = "accountant" },
            CancellationToken.None);

        response.Status.Should().Be(InvoiceStatuses.Paid);
        _auditRepository.Verify(repository => repository.Add(It.IsAny<BillingAuditLog>()), Times.Never);
        _invoiceRepository.Verify(
            repository => repository.SaveChangesAsync(It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ConfirmPayment_CanceledInvoice_ThrowsInvoiceAlreadyCanceled()
    {
        _invoiceRepository
            .Setup(repository => repository.FindByIdAsync(InvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildInvoice(InvoiceStatuses.Canceled));

        Func<Task> act = () => BuildConfirmHandler().Handle(
            new ConfirmInvoicePaymentCommand { InvoiceId = InvoiceId, Actor = "accountant" },
            CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(BillingErrorCodes.InvoiceAlreadyCanceled);
    }

    [Fact]
    public async Task ConfirmPayment_InvoiceNotFound_ThrowsInvoiceNotFound()
    {
        _invoiceRepository
            .Setup(repository => repository.FindByIdAsync(InvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Invoice?)null);

        Func<Task> act = () => BuildConfirmHandler().Handle(
            new ConfirmInvoicePaymentCommand { InvoiceId = InvoiceId, Actor = "accountant" },
            CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(BillingErrorCodes.InvoiceNotFound);
    }

    [Fact]
    public async Task ConfirmPayment_EmptyActor_ThrowsValidationFailed()
    {
        Func<Task> act = () => BuildConfirmHandler().Handle(
            new ConfirmInvoicePaymentCommand { InvoiceId = InvoiceId, Actor = " " },
            CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(ErrorCodes.Common.ValidationFailed);
    }

    [Fact]
    public async Task ConfirmPayment_SubscriptionNotFound_ThrowsSubscriptionNotFound()
    {
        _invoiceRepository
            .Setup(repository => repository.FindByIdAsync(InvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildInvoice());
        _planStore
            .Setup(store => store.FindAssignmentAsync(TenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((TenantPlanAssignment?)null);

        Func<Task> act = () => BuildConfirmHandler().Handle(
            new ConfirmInvoicePaymentCommand { InvoiceId = InvoiceId, Actor = "accountant" },
            CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(BillingErrorCodes.SubscriptionNotFound);
    }

    [Fact]
    public async Task ConfirmPayment_PlanMissing_ThrowsPlanNotFound()
    {
        _invoiceRepository
            .Setup(repository => repository.FindByIdAsync(InvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildInvoice());
        _planStore
            .Setup(store => store.FindAssignmentAsync(TenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildAssignment(nameof(TenantSubscriptionStatus.Active)));
        _planRepository
            .Setup(repository => repository.FindByIdAsync(PlanId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Plan?)null);

        Func<Task> act = () => BuildConfirmHandler().Handle(
            new ConfirmInvoicePaymentCommand { InvoiceId = InvoiceId, Actor = "accountant" },
            CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(BillingErrorCodes.PlanNotFound);
    }
}
