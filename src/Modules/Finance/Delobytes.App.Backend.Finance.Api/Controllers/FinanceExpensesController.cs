using Delobytes.App.Backend.Finance.Application.Commands;
using Delobytes.App.Backend.Finance.Application.Models;
using Delobytes.App.Backend.Finance.Application.Queries;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Delobytes.App.Backend.Finance.Api.Controllers;

/// <summary>
/// Manual periodic expenses and their categories.
/// </summary>
[ApiController]
[Route("api/finance/expenses")]
[Authorize]
public class FinanceExpensesController : ControllerBase
{
    private readonly IMediator _mediator;

    public FinanceExpensesController(IMediator mediator)
    {
        _mediator = mediator;
    }

    /// <summary>
    /// Returns the tenant's expense categories, seeding the system set on first use.
    /// </summary>
    [HttpGet("categories")]
    [ProducesResponseType(typeof(PnlExpenseCategoryListResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<PnlExpenseCategoryListResponse>> GetCategories(
        CancellationToken cancellationToken)
    {
        PnlExpenseCategoryListResponse response = await _mediator.Send(
            new GetPnlExpenseCategoriesQuery(),
            cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Adds a custom expense category.
    /// </summary>
    [HttpPost("categories")]
    [ProducesResponseType(typeof(PnlExpenseCategoryView), StatusCodes.Status200OK)]
    public async Task<ActionResult<PnlExpenseCategoryView>> CreateCategory(
        [FromBody] CreatePnlExpenseCategoryRequest request,
        CancellationToken cancellationToken)
    {
        PnlExpenseCategoryView response = await _mediator.Send(
            new CreatePnlExpenseCategoryCommand
            {
                Name = request.Name,
            },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Returns the periodic expenses overlapping the requested range.
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(PnlExpenseListResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<PnlExpenseListResponse>> GetExpenses(
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] Guid? channelId,
        [FromQuery] Guid? categoryId,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        CancellationToken cancellationToken)
    {
        (DateOnly periodFrom, DateOnly periodTo) = PnlPeriodQuery.Require(from, to);

        PnlExpenseListResponse response = await _mediator.Send(
            new GetPnlExpensesQuery
            {
                From = periodFrom,
                To = periodTo,
                ChannelId = channelId,
                CategoryId = categoryId,
                Page = page ?? 1,
                PageSize = pageSize ?? GetPnlExpensesQuery.DefaultPageSize,
            },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Adds a manual periodic expense.
    /// </summary>
    [HttpPost]
    [ProducesResponseType(typeof(PnlExpenseEntryView), StatusCodes.Status200OK)]
    public async Task<ActionResult<PnlExpenseEntryView>> CreateExpense(
        [FromBody] SavePnlExpenseRequest request,
        CancellationToken cancellationToken)
    {
        PnlExpenseEntryView response = await _mediator.Send(
            new CreatePnlExpenseCommand
            {
                CategoryId = request.CategoryId,
                ChannelId = request.ChannelId,
                Amount = request.Amount,
                PeriodFrom = request.PeriodFrom,
                PeriodTo = request.PeriodTo,
                DocumentDate = request.DocumentDate,
                Description = request.Description,
            },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Updates a manual periodic expense.
    /// </summary>
    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(PnlExpenseEntryView), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PnlExpenseEntryView>> UpdateExpense(
        Guid id,
        [FromBody] SavePnlExpenseRequest request,
        CancellationToken cancellationToken)
    {
        PnlExpenseMutationResult result = await _mediator.Send(
            new UpdatePnlExpenseCommand
            {
                Id = id,
                CategoryId = request.CategoryId,
                ChannelId = request.ChannelId,
                Amount = request.Amount,
                PeriodFrom = request.PeriodFrom,
                PeriodTo = request.PeriodTo,
                DocumentDate = request.DocumentDate,
                Description = request.Description,
            },
            cancellationToken);

        if (result.NotFound)
        {
            return NotFound(new { message = "Расход не найден." });
        }

        return Ok(result.Entry);
    }

    /// <summary>
    /// Deletes a manual periodic expense.
    /// </summary>
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> DeleteExpense(Guid id, CancellationToken cancellationToken)
    {
        PnlExpenseMutationResult result = await _mediator.Send(
            new DeletePnlExpenseCommand { Id = id },
            cancellationToken);

        return result.NotFound
            ? NotFound(new { message = "Расход не найден." })
            : NoContent();
    }
}

/// <summary>
/// Body of a create or update periodic expense request.
/// </summary>
public sealed class SavePnlExpenseRequest
{
    public Guid CategoryId { get; set; }

    public Guid? ChannelId { get; set; }

    public decimal Amount { get; set; }

    public DateOnly PeriodFrom { get; set; }

    public DateOnly PeriodTo { get; set; }

    public DateOnly? DocumentDate { get; set; }

    public string? Description { get; set; }
}

/// <summary>
/// Body of a custom expense category request.
/// </summary>
public sealed class CreatePnlExpenseCategoryRequest
{
    public string Name { get; set; } = default!;
}
