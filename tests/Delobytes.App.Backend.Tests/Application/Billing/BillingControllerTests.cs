using Delobytes.App.Backend.Billing.Api.Controllers;
using Delobytes.App.Backend.Billing.Application.Models;
using Delobytes.App.Backend.Billing.Application.Queries;
using FluentAssertions;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Moq;

namespace Delobytes.App.Backend.Tests.Application.Billing;

/// <summary>
/// Tests for the Billing read endpoints' controller contract.
/// </summary>
public sealed class BillingControllerTests
{
    private readonly Mock<IMediator> _mediator = new Mock<IMediator>();
    private readonly BillingController _controller;

    public BillingControllerTests()
    {
        _controller = new BillingController(_mediator.Object);
    }

    [Fact]
    public async Task GetPlan_DispatchesQueryAndReturnsOk()
    {
        GetTenantPlanResponse response = new GetTenantPlanResponse
        {
            PlanCode = "trial",
            PlanName = "Пробный",
            Limits = new TenantPlanLimitsResponse { MaxUsers = 5 },
        };

        _mediator
            .Setup(mediator => mediator.Send(It.IsAny<GetTenantPlanQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(response);

        ActionResult<GetTenantPlanResponse> result = await _controller.GetPlan(CancellationToken.None);

        OkObjectResult okResult = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeSameAs(response);
        _mediator.Verify(
            mediator => mediator.Send(It.IsAny<GetTenantPlanQuery>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task GetUsage_DispatchesQueryAndReturnsOk()
    {
        GetTenantUsageResponse response = new GetTenantUsageResponse
        {
            Connections = new TenantUsageMetricResponse { Used = 1, Limit = 2 },
        };

        _mediator
            .Setup(mediator => mediator.Send(It.IsAny<GetTenantUsageQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(response);

        ActionResult<GetTenantUsageResponse> result = await _controller.GetUsage(CancellationToken.None);

        OkObjectResult okResult = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeSameAs(response);
        _mediator.Verify(
            mediator => mediator.Send(It.IsAny<GetTenantUsageQuery>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }
}
