using Delobytes.App.Backend.Billing.Api.Controllers;
using Delobytes.App.Backend.Billing.Application.Commands;
using Delobytes.App.Backend.Billing.Application.Models;
using Delobytes.App.Backend.Billing.Application.Queries;
using FluentAssertions;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;

namespace Delobytes.App.Backend.Tests.Application.Billing;

/// <summary>
/// Contract tests for tenant and back-office billing controllers.
/// </summary>
public sealed class BillingControllersTests
{
    private readonly Mock<IMediator> _mediator = new Mock<IMediator>();

    [Fact]
    public async Task GetPlans_DispatchesQueryAndReturnsOk()
    {
        GetBillingPlansResponse response = new GetBillingPlansResponse();
        _mediator
            .Setup(mediator => mediator.Send(It.IsAny<GetBillingPlansQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(response);
        BillingController controller = new BillingController(_mediator.Object);

        ActionResult<GetBillingPlansResponse> result = await controller.GetPlans(CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        ok.Value.Should().BeSameAs(response);
    }

    [Fact]
    public async Task GetInvoices_DispatchesQueryAndReturnsOk()
    {
        GetInvoicesResponse response = new GetInvoicesResponse();
        _mediator
            .Setup(mediator => mediator.Send(It.IsAny<GetTenantInvoicesQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(response);
        BillingController controller = new BillingController(_mediator.Object);

        ActionResult<GetInvoicesResponse> result = await controller.GetInvoices(CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        ok.Value.Should().BeSameAs(response);
    }

    [Fact]
    public async Task CreateInvoice_DispatchesPlanCodeAndReturnsCreated()
    {
        InvoiceResponse response = new InvoiceResponse { Number = "СЧ-2026-00001" };
        CreateInvoiceCommand? captured = null;
        _mediator
            .Setup(mediator => mediator.Send(It.IsAny<CreateInvoiceCommand>(), It.IsAny<CancellationToken>()))
            .Callback<IRequest<InvoiceResponse>, CancellationToken>(
                (request, _) => captured = (CreateInvoiceCommand)request)
            .ReturnsAsync(response);
        BillingController controller = new BillingController(_mediator.Object);

        ActionResult<InvoiceResponse> result = await controller.CreateInvoice(
            new CreateInvoiceRequest { PlanCode = "standard" },
            CancellationToken.None);

        ObjectResult objectResult = result.Result.Should().BeOfType<ObjectResult>().Subject;
        objectResult.StatusCode.Should().Be(StatusCodes.Status201Created);
        objectResult.Value.Should().BeSameAs(response);
        captured!.PlanCode.Should().Be("standard");
    }

    [Fact]
    public async Task CancelInvoice_DispatchesInvoiceIdAndReturnsOk()
    {
        Guid invoiceId = Guid.NewGuid();
        InvoiceResponse response = new InvoiceResponse();
        CancelInvoiceCommand? captured = null;
        _mediator
            .Setup(mediator => mediator.Send(It.IsAny<CancelInvoiceCommand>(), It.IsAny<CancellationToken>()))
            .Callback<IRequest<InvoiceResponse>, CancellationToken>(
                (request, _) => captured = (CancelInvoiceCommand)request)
            .ReturnsAsync(response);
        BillingController controller = new BillingController(_mediator.Object);

        ActionResult<InvoiceResponse> result = await controller.CancelInvoice(invoiceId, CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        ok.Value.Should().BeSameAs(response);
        captured!.InvoiceId.Should().Be(invoiceId);
    }

    [Fact]
    public async Task GetInvoiceDocument_ReturnsHtmlContentFromQuery()
    {
        Guid invoiceId = Guid.NewGuid();
        _mediator
            .Setup(mediator => mediator.Send(It.IsAny<GetInvoiceDocumentQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new InvoiceDocumentResponse
            {
                FileName = "invoice-1.html",
                ContentType = "text/html; charset=utf-8",
                Content = "<html></html>",
            });
        BillingController controller = new BillingController(_mediator.Object);

        IActionResult result = await controller.GetInvoiceDocument(invoiceId, "invoice", CancellationToken.None);

        ContentResult content = result.Should().BeOfType<ContentResult>().Subject;
        content.ContentType.Should().Be("text/html; charset=utf-8");
        content.Content.Should().Be("<html></html>");
    }

    [Fact]
    public async Task AdminGetInvoices_PassesFiltersAndReturnsOk()
    {
        Guid tenantId = Guid.NewGuid();
        GetInvoicesResponse response = new GetInvoicesResponse();
        GetAdminInvoicesQuery? captured = null;
        _mediator
            .Setup(mediator => mediator.Send(It.IsAny<GetAdminInvoicesQuery>(), It.IsAny<CancellationToken>()))
            .Callback<IRequest<GetInvoicesResponse>, CancellationToken>(
                (request, _) => captured = (GetAdminInvoicesQuery)request)
            .ReturnsAsync(response);
        BillingAdminController controller = new BillingAdminController(_mediator.Object);

        ActionResult<GetInvoicesResponse> result = await controller.GetInvoices(
            "Issued",
            tenantId,
            CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        ok.Value.Should().BeSameAs(response);
        captured!.Status.Should().Be("Issued");
        captured.TenantId.Should().Be(tenantId);
    }

    [Fact]
    public async Task AdminConfirmPayment_PrefersHeaderActorAndReturnsOk()
    {
        Guid invoiceId = Guid.NewGuid();
        InvoiceResponse response = new InvoiceResponse();
        ConfirmInvoicePaymentCommand? captured = null;
        _mediator
            .Setup(mediator => mediator.Send(It.IsAny<ConfirmInvoicePaymentCommand>(), It.IsAny<CancellationToken>()))
            .Callback<IRequest<InvoiceResponse>, CancellationToken>(
                (request, _) => captured = (ConfirmInvoicePaymentCommand)request)
            .ReturnsAsync(response);
        BillingAdminController controller = new BillingAdminController(_mediator.Object);
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        controller.ControllerContext.HttpContext.Request.Headers["X-BackOffice-Actor"] = "header-ops";

        ActionResult<InvoiceResponse> result = await controller.ConfirmPayment(
            invoiceId,
            new ConfirmInvoicePaymentRequest { Actor = "body-ops", Comment = "п/п" },
            CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        ok.Value.Should().BeSameAs(response);
        captured!.InvoiceId.Should().Be(invoiceId);
        captured.Actor.Should().Be("header-ops");
        captured.Comment.Should().Be("п/п");
    }

    [Fact]
    public async Task AdminSetOverride_DispatchesLimitFieldsAndReturnsOk()
    {
        Guid tenantId = Guid.NewGuid();
        AdminSubscriptionResponse response = new AdminSubscriptionResponse();
        SetEntitlementOverrideCommand? captured = null;
        _mediator
            .Setup(mediator => mediator.Send(It.IsAny<SetEntitlementOverrideCommand>(), It.IsAny<CancellationToken>()))
            .Callback<IRequest<AdminSubscriptionResponse>, CancellationToken>(
                (request, _) => captured = (SetEntitlementOverrideCommand)request)
            .ReturnsAsync(response);
        BillingAdminController controller = new BillingAdminController(_mediator.Object);
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };

        ActionResult<AdminSubscriptionResponse> result = await controller.SetOverride(
            tenantId,
            new SetEntitlementOverrideRequest
            {
                Actor = "ops",
                Reason = "индивидуально",
                MaxConnections = 5,
                MaxUsers = 6,
                MaxSkus = 7,
                MaxOrdersPerPeriod = 8,
                MaxBackgroundJobsParallelism = 3,
            },
            CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        ok.Value.Should().BeSameAs(response);
        captured!.TenantId.Should().Be(tenantId);
        captured.MaxConnections.Should().Be(5);
        captured.MaxUsers.Should().Be(6);
        captured.MaxSkus.Should().Be(7);
        captured.MaxOrdersPerPeriod.Should().Be(8);
        captured.MaxBackgroundJobsParallelism.Should().Be(3);
        captured.Actor.Should().Be("ops");
        captured.Reason.Should().Be("индивидуально");
    }
}
