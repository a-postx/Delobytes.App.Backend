using System.Text.Json;
using Delobytes.App.Backend.Billing.Application.Commands;
using Delobytes.App.Backend.Billing.Application.Interfaces;
using Delobytes.App.Backend.Billing.Application.Models;
using Delobytes.App.Backend.Billing.Application.Options;
using Delobytes.App.Backend.Billing.Contracts.Errors;
using Delobytes.App.Backend.Billing.Domain.Entities;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Identity;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Contracts.Tenancy;
using Delobytes.Testing;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Moq;

namespace Delobytes.App.Backend.Tests.Application.Billing;

/// <summary>
/// Tests for invoice creation: purchasability, buyer requisites, single open invoice, VAT and snapshots.
/// </summary>
public sealed class CreateInvoiceCommandHandlerTests
{
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid TenantId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid UserId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private readonly Mock<ITenantContext> _tenantContext = new();
    private readonly Mock<IUserContext> _userContext = new();
    private readonly Mock<IPlanRepository> _planRepository = new();
    private readonly Mock<IInvoiceRepository> _invoiceRepository = new();
    private readonly Mock<IBillingAuditRepository> _auditRepository = new();
    private readonly Mock<IBillingSequenceStore> _sequenceStore = new();
    private readonly Mock<IBillingTransactionFactory> _transactionFactory = new();
    private readonly Mock<IBillingTransaction> _transaction = new();
    private readonly Mock<ITenantBillingProfileProvider> _profileProvider = new();
    private readonly Mock<IIssuerRequisitesProvider> _issuerRequisitesProvider = new();
    private readonly BillingOptions _options;
    private IssuerRequisitesSnapshot _issuerSnapshot = BuildIssuerSnapshot();
    private Invoice? _savedInvoice;
    private BillingAuditLog? _savedAudit;

    private static IssuerRequisitesSnapshot BuildIssuerSnapshot(decimal vatRatePercent = 20m)
    {
        return new IssuerRequisitesSnapshot
        {
            Id = Guid.NewGuid(),
            LegalForm = IssuerLegalForm.Organization,
            LegalName = "ООО «Поставщик»",
            Inn = "7707083893",
            Kpp = "770001001",
            Ogrn = "1027700132195",
            LegalAddress = "Самара",
            DirectorName = "Иванов",
            BankName = "Банк",
            BankAccount = "40702810000000000002",
            Bik = "044525225",
            CorrespondentAccount = "30101810400000000225",
            VatRatePercent = vatRatePercent,
        };
    }

    public CreateInvoiceCommandHandlerTests()
    {
        _options = new BillingOptions
        {
            InvoicePaymentTermDays = 7,
            InvoiceNumberPrefix = "СЧ",
        };

        _issuerRequisitesProvider
            .Setup(provider => provider.GetActiveAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Returns((DateTimeOffset _, CancellationToken _) => Task.FromResult<IssuerRequisitesSnapshot?>(_issuerSnapshot));

        _tenantContext.SetupGet(context => context.TenantId).Returns(TenantId);
        _userContext.SetupGet(context => context.UserId).Returns(UserId);
        _sequenceStore
            .Setup(store => store.NextAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(42);
        _transactionFactory
            .Setup(factory => factory.BeginAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(_transaction.Object);
        _transaction
            .Setup(transaction => transaction.CommitAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _transaction
            .Setup(transaction => transaction.RollbackAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _transaction
            .Setup(transaction => transaction.DisposeAsync())
            .Returns(ValueTask.CompletedTask);
        _profileProvider
            .Setup(provider => provider.GetAsync(TenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TenantBillingProfile
            {
                LegalName = "ООО «Покупатель»",
                Inn = "7712345671",
                Kpp = "770101001",
                Ogrn = "1027700132195",
                LegalAddress = "Москва",
            });
        _invoiceRepository
            .Setup(repository => repository.FindOpenByTenantAsync(TenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Invoice?)null);
        _invoiceRepository
            .Setup(repository => repository.Add(It.IsAny<Invoice>()))
            .Callback<Invoice>(invoice => _savedInvoice = invoice);
        _invoiceRepository
            .Setup(repository => repository.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);
        _auditRepository
            .Setup(repository => repository.Add(It.IsAny<BillingAuditLog>()))
            .Callback<BillingAuditLog>(log => _savedAudit = log);
    }

    private static Plan BuildPlan(
        string code = "standard",
        bool isPublic = true,
        int periodMonths = 1,
        decimal price = 9900m)
    {
        return new Plan
        {
            Id = Guid.Parse("33333333-3333-3333-3333-333333333333"),
            Code = code,
            Name = "Бизнес",
            Description = "Тариф",
            IsPublic = isPublic,
            Price = price,
            Currency = "RUB",
            BillingPeriodMonths = periodMonths,
            MaxConnections = 10,
            MaxUsers = 10,
            MaxSkus = 50000,
            MaxOrdersPerPeriod = 200000,
            MaxBackgroundJobsParallelism = 2,
            CreatedAt = Now,
            UpdatedAt = Now,
        };
    }

    private CreateInvoiceCommandHandler BuildHandler()
    {
        return new CreateInvoiceCommandHandler(
            _tenantContext.Object,
            _userContext.Object,
            _planRepository.Object,
            _invoiceRepository.Object,
            _auditRepository.Object,
            _sequenceStore.Object,
            _transactionFactory.Object,
            _profileProvider.Object,
            _issuerRequisitesProvider.Object,
            Microsoft.Extensions.Options.Options.Create(_options),
            new FixedTimeProvider(Now));
    }

    [Fact]
    public async Task Handle_ValidPlanAndProfile_CreatesIssuedInvoiceWithSnapshotsVatAndAudit()
    {
        Plan plan = BuildPlan();
        _planRepository
            .Setup(repository => repository.FindByCodeAsync("standard", It.IsAny<CancellationToken>()))
            .ReturnsAsync(plan);

        InvoiceResponse response = await BuildHandler().Handle(
            new CreateInvoiceCommand { PlanCode = "standard" },
            CancellationToken.None);

        Invoice invoice = _savedInvoice!;
        invoice.Id.Should().NotBeEmpty();
        invoice.TenantId.Should().Be(TenantId);
        invoice.PlanId.Should().Be(plan.Id);
        invoice.Number.Should().Be("СЧ-2026-00042");
        invoice.Status.Should().Be(InvoiceStatuses.Issued);
        invoice.PlanCode.Should().Be("standard");
        invoice.PlanName.Should().Be("Бизнес");
        invoice.PeriodMonths.Should().Be(1);
        invoice.Amount.Should().Be(9900m);
        invoice.VatRatePercent.Should().Be(20);
        invoice.VatAmount.Should().Be(1650m);
        invoice.IssuedAt.Should().Be(Now);
        invoice.DueAt.Should().Be(Now.AddDays(7));

        BillingPartySnapshot? buyer =
            JsonSerializer.Deserialize<BillingPartySnapshot>(invoice.BuyerSnapshotJson);
        buyer!.LegalName.Should().Be("ООО «Покупатель»");
        buyer.Inn.Should().Be("7712345671");
        buyer.Ogrn.Should().Be("1027700132195");
        buyer.Bik.Should().BeNull();
        buyer.BankAccount.Should().BeNull();

        BillingPartySnapshot? seller =
            JsonSerializer.Deserialize<BillingPartySnapshot>(invoice.SellerSnapshotJson);
        seller!.LegalName.Should().Be("ООО «Поставщик»");
        seller.Inn.Should().Be("7707083893");
        seller.Ogrn.Should().Be("1027700132195");
        seller.Bik.Should().Be("044525225");

        _savedAudit!.Action.Should().Be("invoice.created");
        _savedAudit.ActorType.Should().Be("TenantUser");
        _savedAudit.Actor.Should().Be(UserId.ToString());
        _savedAudit.EntityId.Should().Be(invoice.Id);

        response.Number.Should().Be("СЧ-2026-00042");
        response.Status.Should().Be(InvoiceStatuses.Issued);
        _invoiceRepository.Verify(
            repository => repository.SaveChangesAsync(It.IsAny<CancellationToken>()),
            Times.Once);
        _transaction.Verify(
            transaction => transaction.CommitAsync(It.IsAny<CancellationToken>()),
            Times.Once);
        _transaction.Verify(
            transaction => transaction.RollbackAsync(It.IsAny<CancellationToken>()),
            Times.Never);
        _transaction.Verify(
            transaction => transaction.DisposeAsync(),
            Times.Once);
    }

    [Fact]
    public async Task Handle_PlanNotFound_ThrowsPlanNotFound()
    {
        _planRepository
            .Setup(repository => repository.FindByCodeAsync("missing", It.IsAny<CancellationToken>()))
            .ReturnsAsync((Plan?)null);

        Func<Task> act = () => BuildHandler().Handle(
            new CreateInvoiceCommand { PlanCode = "missing" },
            CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(BillingErrorCodes.PlanNotFound);
    }

    [Theory]
    [InlineData(false, 9900)]
    [InlineData(true, 0)]
    public async Task Handle_PlanIsNotPurchasable_ThrowsPlanNotPurchasable(bool isPublic, decimal price)
    {
        Plan plan = BuildPlan(code: "standard", isPublic: isPublic, price: price);
        _planRepository
            .Setup(repository => repository.FindByCodeAsync("standard", It.IsAny<CancellationToken>()))
            .ReturnsAsync(plan);

        Func<Task> act = () => BuildHandler().Handle(
            new CreateInvoiceCommand { PlanCode = "standard" },
            CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(BillingErrorCodes.PlanNotPurchasable);
    }

    [Fact]
    public async Task Handle_ProfileMissing_ThrowsBuyerRequisitesIncomplete()
    {
        Plan plan = BuildPlan();
        _planRepository
            .Setup(repository => repository.FindByCodeAsync("standard", It.IsAny<CancellationToken>()))
            .ReturnsAsync(plan);
        _profileProvider
            .Setup(provider => provider.GetAsync(TenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((TenantBillingProfile?)null);

        Func<Task> act = () => BuildHandler().Handle(
            new CreateInvoiceCommand { PlanCode = "standard" },
            CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(BillingErrorCodes.BuyerRequisitesIncomplete);
    }

    [Fact]
    public async Task Handle_OpenInvoiceAlreadyExists_ThrowsInvoiceOpenExists()
    {
        Plan plan = BuildPlan();
        _planRepository
            .Setup(repository => repository.FindByCodeAsync("standard", It.IsAny<CancellationToken>()))
            .ReturnsAsync(plan);
        _invoiceRepository
            .Setup(repository => repository.FindOpenByTenantAsync(TenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Invoice { Id = Guid.NewGuid(), TenantId = TenantId, Status = InvoiceStatuses.Issued });

        Func<Task> act = () => BuildHandler().Handle(
            new CreateInvoiceCommand { PlanCode = "standard" },
            CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(BillingErrorCodes.InvoiceOpenExists);
    }

    [Fact]
    public async Task Handle_WithoutTenant_ThrowsUnauthorizedAccessException()
    {
        _tenantContext.SetupGet(context => context.TenantId).Returns((Guid?)null);

        Func<Task> act = () => BuildHandler().Handle(
            new CreateInvoiceCommand { PlanCode = "standard" },
            CancellationToken.None);

        await act.Should().ThrowAsync<UnauthorizedAccessException>();
    }

    [Fact]
    public async Task Handle_ZeroVatRate_StoresZeroVat()
    {
        Plan plan = BuildPlan(price: 1000m);
        _issuerSnapshot = BuildIssuerSnapshot(vatRatePercent: 0m);
        _planRepository
            .Setup(repository => repository.FindByCodeAsync("standard", It.IsAny<CancellationToken>()))
            .ReturnsAsync(plan);

        InvoiceResponse response = await BuildHandler().Handle(
            new CreateInvoiceCommand { PlanCode = "standard" },
            CancellationToken.None);

        response.VatAmount.Should().Be(0m);
        response.VatRatePercent.Should().Be(0);
    }

    [Fact]
    public async Task Handle_NoActiveSellerRequisites_ThrowsSellerRequisitesIncomplete()
    {
        Plan plan = BuildPlan();
        _planRepository
            .Setup(repository => repository.FindByCodeAsync("standard", It.IsAny<CancellationToken>()))
            .ReturnsAsync(plan);
        _issuerRequisitesProvider
            .Setup(provider => provider.GetActiveAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IssuerRequisitesSnapshot?)null);

        Func<Task> act = () => BuildHandler().Handle(
            new CreateInvoiceCommand { PlanCode = "standard" },
            CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(BillingErrorCodes.SellerRequisitesIncomplete);
    }

    [Fact]
    public async Task Handle_IndividualEntrepreneurBuyerWithOgrnipAndNoKpp_CreatesInvoice()
    {
        Plan plan = BuildPlan();
        _planRepository
            .Setup(repository => repository.FindByCodeAsync("standard", It.IsAny<CancellationToken>()))
            .ReturnsAsync(plan);
        _profileProvider
            .Setup(provider => provider.GetAsync(TenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TenantBillingProfile
            {
                LegalName = "ИП Иванов И.И.",
                Inn = "771234567859",
                Ogrnip = "304500116000157",
                LegalAddress = "Самара",
            });

        InvoiceResponse response = await BuildHandler().Handle(
            new CreateInvoiceCommand { PlanCode = "standard" },
            CancellationToken.None);

        response.Status.Should().Be(InvoiceStatuses.Issued);
    }

    [Fact]
    public async Task Handle_SaveChangesFails_RollsBackTransactionAndRethrows()
    {
        Plan plan = BuildPlan();
        _planRepository
            .Setup(repository => repository.FindByCodeAsync("standard", It.IsAny<CancellationToken>()))
            .ReturnsAsync(plan);
        _invoiceRepository
            .Setup(repository => repository.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("db failure"));

        Func<Task> act = () => BuildHandler().Handle(
            new CreateInvoiceCommand { PlanCode = "standard" },
            CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("db failure");
        _transactionFactory.Verify(
            factory => factory.BeginAsync(It.IsAny<CancellationToken>()),
            Times.Once);
        _transaction.Verify(
            transaction => transaction.CommitAsync(It.IsAny<CancellationToken>()),
            Times.Never);
        _transaction.Verify(
            transaction => transaction.RollbackAsync(It.IsAny<CancellationToken>()),
            Times.Once);
        _transaction.Verify(
            transaction => transaction.DisposeAsync(),
            Times.Once);
    }
}
