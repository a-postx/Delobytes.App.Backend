using Delobytes.App.Backend.Finance.Application.Queries;
using FluentValidation;
using FluentValidation.Results;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Delobytes.App.Backend.Finance.Api.Controllers;

/// <summary>
/// Read endpoint of the margin dashboard. It is separate from the overview endpoint on purpose:
/// the dashboard reads its own response shape and does not change the endpoint the current
/// overview page relies on.
/// </summary>
[ApiController]
[Route("api/finance/margin-dashboard")]
[Authorize]
public class FinanceMarginDashboardController : ControllerBase
{
    private readonly IMediator _mediator;

    /// <summary>
    /// Initializes a new instance of the <see cref="FinanceMarginDashboardController"/> class.
    /// </summary>
    public FinanceMarginDashboardController(IMediator mediator)
    {
        _mediator = mediator;
    }

    /// <summary>
    /// Returns the whole margin dashboard of a period in one response: the margin with its
    /// comparison, coverage, tax layer and revenue structure, the channels with their coverage and
    /// margin share, and the dynamics series split by channel. The series covers <c>from</c>..<c>to</c>
    /// at the bucket size given by the horizon.
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(PnlMarginDashboardResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<PnlMarginDashboardResponse>> Get(
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] DateOnly? compareFrom,
        [FromQuery] DateOnly? compareTo,
        [FromQuery] string? horizon,
        [FromQuery] DateOnly? asOf,
        CancellationToken cancellationToken)
    {
        (DateOnly periodFrom, DateOnly periodTo) = PnlPeriodQuery.Require(from, to);

        MarginHorizon parsedHorizon = MarginHorizon.Month;

        if (horizon != null
            && (!Enum.TryParse(horizon, ignoreCase: true, out parsedHorizon)
                || !Enum.IsDefined(parsedHorizon)))
        {
            throw new ValidationException(
                new[]
                {
                    new ValidationFailure(nameof(horizon), "Горизонт должен быть одним из: month, week, day."),
                });
        }

        PnlMarginDashboardResponse response = await _mediator.Send(
            new GetMarginDashboardQuery
            {
                Filter = new PnlQueryFilter
                {
                    From = periodFrom,
                    To = periodTo,
                    Completeness = PnlCompletenessFilter.All,
                },
                ComparisonFrom = compareFrom,
                ComparisonTo = compareTo,
                Horizon = parsedHorizon,
                AsOf = asOf,
            },
            cancellationToken);

        return Ok(response);
    }
}
