using Delobytes.App.Backend.Billing.Application.Interfaces;
using Delobytes.App.Backend.Billing.Application.Models;
using Delobytes.App.Backend.Billing.Domain;
using Delobytes.App.Backend.Billing.Application.Queries;
using Delobytes.App.Backend.Billing.Contracts.Errors;
using Delobytes.App.Backend.Billing.Domain.Entities;
using Delobytes.App.Backend.Billing.Infrastructure.Services;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Contracts.Tenancy;
using Delobytes.Testing;
using FluentAssertions;
using Moq;

namespace Delobytes.App.Backend.Tests.Application.Billing;

/// <summary>
/// Tests for billing queries, document availability and printable document rendering.
/// </summary>
public sealed class BillingQueriesAndRendererTests
{
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid TenantId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid InvoiceId = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid PlanId = Guid.Parse("33333333-3333-3333-3333-333333333333");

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
            PlanName = "Бизнес <премиум>",
            PeriodMonths = 1,
            UnitPrice = 9900m,
            Amount = 9900m,
            VatRatePercent = 20,
            VatAmount = 1650m,
            Currency = "RUB",
            BuyerSnapshotJson = "{\"LegalName\":\"ООО <Покупатель>\",\"Inn\":\"7701234567\"}",
            SellerSnapshotJson = "{\"LegalName\":\"ООО Поставщик\",\"Inn\":\"7700000000\",\"DirectorName\":\"Иванов\"}",
            IssuedAt = Now.AddDays(-2),
            DueAt = Now.AddDays(-3),
            PaidAt = status == InvoiceStatuses.Paid ? Now.AddHours(-1) : null,
            CreatedAt = Now.AddDays(-2),
            UpdatedAt = Now.AddDays(-2),
        };
    }

    [Fact]
    public void Renderer_Invoice_ContainsTitlePartiesEscapedNamesTotalsAndVat()
    {
        BillingDocumentRenderer renderer = new BillingDocumentRenderer();

        string html = renderer.RenderInvoice(BuildInvoice());

        html.Should().Contain("Счёт на оплату № СЧ-2026-00001 от 25.12.2026");
        html.Should().Contain("ООО &lt;Покупатель&gt;");
        html.Should().Contain("ООО Поставщик");
        html.Should().Contain("Бизнес &lt;премиум&gt;");
        html.Should().Contain("Итого к оплате:");
        html.Should().Contain("В том числе НДС 20%");
        html.Should().Contain("Срок оплаты: до 24.12.2026");
        html.Should().NotContain("Акт оказанных услуг");
    }

    [Fact]
    public void Renderer_PaidInvoiceAct_ContainsActTitleAndSigningDate()
    {
        BillingDocumentRenderer renderer = new BillingDocumentRenderer();

        string html = renderer.RenderAct(BuildInvoice(InvoiceStatuses.Paid));

        html.Should().Contain("Акт оказанных услуг № СЧ-2026-00001 от 25.12.2026");
        html.Should().Contain("Дата подписания акта: 27.12.2026");
        html.Should().Contain("Иванов");
        html.Should().NotContain("Срок оплаты");
    }

    [Fact]
    public void Renderer_MalformedSnapshotsOrNoVat_RendersWithoutThrowing()
    {
        Invoice invoice = BuildInvoice();
        invoice.BuyerSnapshotJson = "not-json";
        invoice.SellerSnapshotJson = "null";
        invoice.VatRatePercent = 0;
        invoice.VatAmount = 0m;
        BillingDocumentRenderer renderer = new BillingDocumentRenderer();

        string html = renderer.RenderInvoice(invoice);

        html.Should().Contain("Счёт на оплату");
        html.Should().Contain("Без НДС.");
    }

    [Fact]
    public async Task GetInvoiceDocument_InvoiceKind_ReturnsInvoiceHtml()
    {
        Mock<ITenantContext> tenantContext = new Mock<ITenantContext>();
        tenantContext.SetupGet(context => context.TenantId).Returns(TenantId);
        Mock<IInvoiceRepository> repository = new Mock<IInvoiceRepository>();
        repository
            .Setup(item => item.FindByIdForTenantAsync(InvoiceId, TenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildInvoice());
        BillingDocumentRenderer renderer = new BillingDocumentRenderer();
        GetInvoiceDocumentQueryHandler handler = new GetInvoiceDocumentQueryHandler(
            tenantContext.Object,
            repository.Object,
            renderer);

        InvoiceDocumentResponse response = await handler.Handle(
            new GetInvoiceDocumentQuery { InvoiceId = InvoiceId, Kind = " Invoice " },
            CancellationToken.None);

        response.FileName.Should().Be("invoice-СЧ-2026-00001.html");
        response.ContentType.Should().Be("text/html; charset=utf-8");
        response.Content.Should().Contain("Счёт на оплату");
    }

    [Fact]
    public async Task GetInvoiceDocument_PaidActKind_ReturnsActHtml()
    {
        Mock<ITenantContext> tenantContext = new Mock<ITenantContext>();
        tenantContext.SetupGet(context => context.TenantId).Returns(TenantId);
        Mock<IInvoiceRepository> repository = new Mock<IInvoiceRepository>();
        repository
            .Setup(item => item.FindByIdForTenantAsync(InvoiceId, TenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildInvoice(InvoiceStatuses.Paid));
        GetInvoiceDocumentQueryHandler handler = new GetInvoiceDocumentQueryHandler(
            tenantContext.Object,
            repository.Object,
            new BillingDocumentRenderer());

        InvoiceDocumentResponse response = await handler.Handle(
            new GetInvoiceDocumentQuery { InvoiceId = InvoiceId, Kind = "act" },
            CancellationToken.None);

        response.FileName.Should().Be("act-СЧ-2026-00001.html");
        response.Content.Should().Contain("Акт оказанных услуг");
    }

    [Fact]
    public async Task GetInvoiceDocument_ActForUnpaidInvoice_ThrowsActNotAvailable()
    {
        Mock<ITenantContext> tenantContext = new Mock<ITenantContext>();
        tenantContext.SetupGet(context => context.TenantId).Returns(TenantId);
        Mock<IInvoiceRepository> repository = new Mock<IInvoiceRepository>();
        repository
            .Setup(item => item.FindByIdForTenantAsync(InvoiceId, TenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildInvoice(InvoiceStatuses.Issued));
        GetInvoiceDocumentQueryHandler handler = new GetInvoiceDocumentQueryHandler(
            tenantContext.Object,
            repository.Object,
            new BillingDocumentRenderer());

        Func<Task> act = () => handler.Handle(
            new GetInvoiceDocumentQuery { InvoiceId = InvoiceId, Kind = "act" },
            CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(BillingErrorCodes.ActNotAvailable);
    }

    [Fact]
    public async Task GetInvoiceDocument_UnknownKind_ThrowsValidationFailed()
    {
        Mock<ITenantContext> tenantContext = new Mock<ITenantContext>();
        tenantContext.SetupGet(context => context.TenantId).Returns(TenantId);
        Mock<IInvoiceRepository> repository = new Mock<IInvoiceRepository>();
        repository
            .Setup(item => item.FindByIdForTenantAsync(InvoiceId, TenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildInvoice());
        GetInvoiceDocumentQueryHandler handler = new GetInvoiceDocumentQueryHandler(
            tenantContext.Object,
            repository.Object,
            new BillingDocumentRenderer());

        Func<Task> act = () => handler.Handle(
            new GetInvoiceDocumentQuery { InvoiceId = InvoiceId, Kind = "receipt" },
            CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(ErrorCodes.Common.ValidationFailed);
    }

    [Fact]
    public async Task GetInvoiceDocument_InvoiceOfAnotherTenant_ThrowsInvoiceNotFound()
    {
        Mock<ITenantContext> tenantContext = new Mock<ITenantContext>();
        tenantContext.SetupGet(context => context.TenantId).Returns(Guid.NewGuid());
        Mock<IInvoiceRepository> repository = new Mock<IInvoiceRepository>();
        repository
            .Setup(item => item.FindByIdForTenantAsync(InvoiceId, It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Invoice?)null);
        GetInvoiceDocumentQueryHandler handler = new GetInvoiceDocumentQueryHandler(
            tenantContext.Object,
            repository.Object,
            new BillingDocumentRenderer());

        Func<Task> act = () => handler.Handle(
            new GetInvoiceDocumentQuery { InvoiceId = InvoiceId, Kind = "invoice" },
            CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(BillingErrorCodes.InvoiceNotFound);
    }

    [Fact]
    public async Task GetTenantInvoices_MarksOverdueIssuedInvoice()
    {
        Mock<ITenantContext> tenantContext = new Mock<ITenantContext>();
        tenantContext.SetupGet(context => context.TenantId).Returns(TenantId);
        Mock<IInvoiceRepository> repository = new Mock<IInvoiceRepository>();
        repository
            .Setup(item => item.GetByTenantAsync(TenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Invoice> { BuildInvoice(), BuildInvoice(InvoiceStatuses.Paid) });
        GetTenantInvoicesQueryHandler handler = new GetTenantInvoicesQueryHandler(
            tenantContext.Object,
            repository.Object,
            new FixedTimeProvider(Now));

        GetInvoicesResponse response = await handler.Handle(new GetTenantInvoicesQuery(), CancellationToken.None);

        response.Items.Should().HaveCount(2);
        response.Items[0].IsOverdue.Should().BeTrue();
        response.Items[1].IsOverdue.Should().BeFalse();
    }

    [Fact]
    public async Task GetAdminInvoices_PassesFiltersAndMapsResponse()
    {
        Mock<IInvoiceRepository> repository = new Mock<IInvoiceRepository>();
        repository
            .Setup(item => item.GetAdminListAsync("Issued", TenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Invoice> { BuildInvoice() });
        GetAdminInvoicesQueryHandler handler = new GetAdminInvoicesQueryHandler(
            repository.Object,
            new FixedTimeProvider(Now));

        GetInvoicesResponse response = await handler.Handle(
            new GetAdminInvoicesQuery { Status = "Issued", TenantId = TenantId },
            CancellationToken.None);

        response.Items.Should().ContainSingle();
        response.Items[0].Number.Should().Be("СЧ-2026-00001");
        repository.Verify(
            item => item.GetAdminListAsync("Issued", TenantId, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task GetBillingPlans_MapsPublicPaidPlanLimits()
    {
        Mock<IPlanRepository> repository = new Mock<IPlanRepository>();
        repository
            .Setup(item => item.GetPublicPaidPlansAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Plan>
            {
                new Plan
                {
                    Id = PlanId,
                    Code = "standard",
                    Name = "Бизнес",
                    Description = "Тариф",
                    IsPublic = true,
                    Price = 9900m,
                    Currency = "RUB",
                    BillingPeriodMonths = 1,
                    MaxConnections = 10,
                    MaxUsers = 10,
                    MaxSkus = 50000,
                    MaxOrdersPerPeriod = 200000,
                    MaxBackgroundJobsParallelism = 2,
                },
            });
        GetBillingPlansQueryHandler handler = new GetBillingPlansQueryHandler(repository.Object);

        GetBillingPlansResponse response = await handler.Handle(new GetBillingPlansQuery(), CancellationToken.None);

        response.Items.Should().ContainSingle();
        response.Items[0].Code.Should().Be("standard");
        response.Items[0].Price.Should().Be(9900m);
        response.Items[0].Limits.MaxConnections.Should().Be(10);
        response.Items[0].Limits.MaxBackgroundJobsParallelism.Should().Be(2);
    }

    [Fact]
    public async Task GetTenantPlan_MapsSubscriptionStateAndLimits()
    {
        Mock<ITenantEntitlementsProvider> provider = new Mock<ITenantEntitlementsProvider>();
        provider
            .Setup(item => item.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Contracts.Tenancy.TenantEntitlements
            {
                TenantId = TenantId,
                PlanCode = "standard",
                PlanName = "Бизнес",
                PlanIsPublic = true,
                Status = Contracts.Tenancy.TenantSubscriptionStatus.Active,
                MaxConnections = 10,
                MaxUsers = 10,
                MaxSkus = 50000,
                MaxOrdersPerPeriod = 200000,
                MaxBackgroundJobsParallelism = 2,
            });
        GetTenantPlanQueryHandler handler = new GetTenantPlanQueryHandler(provider.Object);

        GetTenantPlanResponse response = await handler.Handle(new GetTenantPlanQuery(), CancellationToken.None);

        response.PlanCode.Should().Be("standard");
        response.Status.Should().Be("Active");
        response.HasServiceAccess.Should().BeTrue();
        response.Limits.MaxUsers.Should().Be(10);
    }
}
