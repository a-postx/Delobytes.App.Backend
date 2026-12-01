using Delobytes.App.Backend.Catalog.Application.Commands.ProductCosts;
using Delobytes.App.Backend.Catalog.Application.Queries.Products;
using Delobytes.App.Backend.Catalog.Domain.Enums;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Delobytes.App.Backend.Catalog.Api.Controllers;

/// <summary>
/// Cost calculation and cost-basis endpoints for products.
/// Provides the single-product detailed breakdown, the unsaved-composition preview and the
/// versioned single-figure cost that replaces the component basis.
/// </summary>
[ApiController]
[Route("api/catalogs/product-costs")]
[Authorize]
public class ProductCostsController : ControllerBase
{
    private readonly IMediator _mediator;

    public ProductCostsController(IMediator mediator)
    {
        _mediator = mediator;
    }

    /// <summary>
    /// Returns the detailed cost breakdown of a single product.
    /// Includes line-by-line BOM detail and warnings.
    /// </summary>
    /// <param name="productId">Product identifier.</param>
    /// <param name="asOf">Optional date in yyyy-MM-dd format; defaults to today.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    [HttpGet("{productId:guid}")]
    public async Task<ActionResult<GetProductCostResponse>> GetSingle(
        Guid productId,
        [FromQuery] DateOnly? asOf,
        CancellationToken cancellationToken)
    {
        GetProductCostResponse response = await _mediator.Send(
            new GetProductCostQuery
            {
                ProductId = productId,
                AsOf = asOf,
            },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Returns the cost history as periods of constant cost, recalculated from the input versions,
    /// so the client can show how the current cost was reached. The last period is the one in force.
    /// </summary>
    /// <param name="productId">Product identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    [HttpGet("{productId:guid}/history")]
    public async Task<ActionResult<GetProductCostPeriodsResponse>> GetCostPeriods(
        Guid productId,
        CancellationToken cancellationToken)
    {
        GetProductCostPeriodsResponse response = await _mediator.Send(
            new GetProductCostPeriodsQuery { ProductId = productId },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Prices a composition that has not been saved yet. Nothing is persisted, so the editor can
    /// offer a "what would this cost" preview without the side effect of writing the draft.
    /// </summary>
    /// <param name="productId">Product the draft composition belongs to.</param>
    /// <param name="request">Draft composition and the optional date to resolve inputs against.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    [HttpPost("{productId:guid}/preview")]
    public async Task<ActionResult<PreviewProductBomCostResponse>> Preview(
        Guid productId,
        [FromBody] PreviewProductBomCostRequest request,
        CancellationToken cancellationToken)
    {
        PreviewProductBomCostResponse response = await _mediator.Send(
            new PreviewProductBomCostQuery
            {
                ProductId = productId,
                Lines = request.Lines,
                AsOf = request.AsOf,
            },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Switches the product cost basis. A single-figure cost closes the composition from today, and
    /// a composition closes the figure, in one transaction: the two bases never overlap in time.
    /// </summary>
    /// <param name="productId">Product identifier.</param>
    /// <param name="request">Target basis, the figure and, when switching to components, the composition.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    [HttpPut("{productId:guid}/basis")]
    public async Task<ActionResult<SetProductCostBasisResponse>> SetBasis(
        Guid productId,
        [FromBody] SetProductCostBasisRequest request,
        CancellationToken cancellationToken)
    {
        SetProductCostBasisResponse response = await _mediator.Send(
            new SetProductCostBasisCommand
            {
                ProductId = productId,
                Basis = request.Basis,
                DirectCostPerUnit = request.DirectCostPerUnit,
                Lines = request.Lines,
            },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Returns every version of the single-figure cost, newest first, so the client can draw the
    /// entered figure as a step chart over time.
    /// </summary>
    /// <param name="productId">Product identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    [HttpGet("{productId:guid}/direct-cost/versions")]
    public async Task<ActionResult<GetProductDirectCostHistoryResponse>> GetDirectCostHistory(
        Guid productId,
        CancellationToken cancellationToken)
    {
        GetProductDirectCostHistoryResponse response = await _mediator.Send(
            new GetProductDirectCostHistoryQuery { ProductId = productId },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Corrects the figure that is in force today. A genuine change of figure is a new version via
    /// the basis switch, so this does not touch the version history.
    /// </summary>
    /// <param name="productId">Product identifier.</param>
    /// <param name="id">Version identifier.</param>
    /// <param name="request">Corrected figure.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    [HttpPut("{productId:guid}/direct-cost/{id:guid}")]
    public async Task<IActionResult> UpdateDirectCost(
        Guid productId,
        Guid id,
        [FromBody] UpdateProductDirectCostApiRequest request,
        CancellationToken cancellationToken)
    {
        await _mediator.Send(
            new UpdateProductDirectCostCommand
            {
                Id = id,
                AmountPerUnit = request.AmountPerUnit,
            },
            cancellationToken);

        return NoContent();
    }

    /// <summary>
    /// Withdraws the single-figure cost from today onwards. Earlier dates keep resolving to the
    /// figure the user entered.
    /// </summary>
    /// <param name="productId">Product identifier.</param>
    /// <param name="id">Version identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    [HttpDelete("{productId:guid}/direct-cost/{id:guid}")]
    public async Task<IActionResult> DeleteDirectCost(
        Guid productId,
        Guid id,
        CancellationToken cancellationToken)
    {
        await _mediator.Send(new DeleteProductDirectCostCommand { Id = id }, cancellationToken);

        return NoContent();
    }
}

/// <summary>
/// Body of a cost-basis switch.
/// </summary>
public class SetProductCostBasisRequest
{
    /// <summary>Gets or sets the target basis.</summary>
    public CostBasis Basis { get; set; }

    /// <summary>Gets or sets the full unit cost; required for the single-figure basis.</summary>
    public decimal? DirectCostPerUnit { get; set; }

    /// <summary>
    /// Gets or sets the composition to switch to; required for the component basis when the product
    /// has none in force.
    /// </summary>
    public List<SetProductCostBasisItem>? Lines { get; set; }
}

/// <summary>
/// Body of a correction to the figure in force today.
/// </summary>
public class UpdateProductDirectCostApiRequest
{
    /// <summary>Gets or sets the corrected full unit cost.</summary>
    public decimal AmountPerUnit { get; set; }
}

/// <summary>
/// Body of a draft cost preview: the composition as the user currently sees it in the editor.
/// </summary>
public class PreviewProductBomCostRequest
{
    /// <summary>Gets or sets the draft composition lines.</summary>
    public List<PreviewProductBomCostLine> Lines { get; set; } = new List<PreviewProductBomCostLine>();

    /// <summary>Gets or sets the optional date in yyyy-MM-dd format; defaults to today.</summary>
    public DateOnly? AsOf { get; set; }
}
