using Delobytes.App.Backend.Catalog.Domain.Enums;

namespace Delobytes.App.Backend.Catalog.Application.Queries.Products;

/// <summary>
/// Cost breakdown of a product, shaped for the API surface.
/// </summary>
public class GetProductCostResponse
{
    /// <summary>Gets or sets the product identifier.</summary>
    public Guid ProductId { get; set; }

    /// <summary>Gets or sets the date the input versions were resolved against.</summary>
    public DateOnly AsOfDate { get; set; }

    /// <summary>Gets or sets the cost of material components.</summary>
    public decimal MaterialCost { get; set; }

    /// <summary>Gets or sets the cost of logistics components.</summary>
    public decimal LogisticsCost { get; set; }

    /// <summary>Gets or sets the cost of packaging components.</summary>
    public decimal PackagingCost { get; set; }

    /// <summary>Gets or sets the assembly labour cost.</summary>
    public decimal LaborCost { get; set; }

    /// <summary>
    /// Gets or sets the identifier of the product work rate version that produced <see cref="LaborCost"/>.
    /// Null when the direct-cost basis is in force or no work rate was resolved for the date.
    /// </summary>
    public Guid? ProductWorkRateId { get; set; }

    /// <summary>Gets or sets the identifier of the work rate referenced by <see cref="ProductWorkRateId"/>.</summary>
    public Guid? WorkRateId { get; set; }

    /// <summary>Gets or sets the identifier of the work rate wage version used for the date.</summary>
    public Guid? WorkRateVersionId { get; set; }

    /// <summary>Gets or sets the total cost of one unit.</summary>
    public decimal TotalCost { get; set; }

    /// <summary>Gets or sets which input defined the cost on <see cref="AsOfDate"/>.</summary>
    public CostBasis Basis { get; set; }

    /// <summary>
    /// Gets or sets the single entered figure when <see cref="Basis"/> is direct cost; zero in the
    /// component basis. The buckets stay zero in the direct-cost basis because the figure already
    /// includes labour and is not decomposed.
    /// </summary>
    public decimal DirectCost { get; set; }

    /// <summary>Gets or sets a value indicating whether every input was available on the requested date.</summary>
    public bool IsComplete { get; set; }

    /// <summary>Gets or sets the detailed BOM lines.</summary>
    public List<GetProductCostLineDto> Lines { get; set; } = new List<GetProductCostLineDto>();

    /// <summary>Gets or sets the reasons the breakdown is incomplete.</summary>
    public List<GetProductCostWarningDto> Warnings { get; set; } = new List<GetProductCostWarningDto>();
}

/// <summary>
/// One BOM position of the cost breakdown.
/// </summary>
public class GetProductCostLineDto
{
    /// <summary>Gets or sets the component identifier.</summary>
    public Guid ComponentId { get; set; }

    /// <summary>Gets or sets the component display name.</summary>
    public string ComponentName { get; set; } = default!;

    /// <summary>Gets or sets the component category that decides the cost bucket.</summary>
    public ComponentCategory Category { get; set; }

    /// <summary>Gets or sets the quantity per one unit of the product.</summary>
    public decimal Quantity { get; set; }

    /// <summary>Gets or sets the price effective on the requested date.</summary>
    public decimal PricePerUnit { get; set; }

    /// <summary>Gets or sets the line total.</summary>
    public decimal LineTotal { get; set; }
}

/// <summary>
/// One reason the cost breakdown is incomplete.
/// </summary>
public class GetProductCostWarningDto
{
    /// <summary>Gets or sets the machine-readable warning kind.</summary>
    public string Type { get; set; } = default!;

    /// <summary>Gets or sets the human-readable message.</summary>
    public string Message { get; set; } = default!;

    /// <summary>Gets or sets the component the warning belongs to, if any.</summary>
    public Guid? ComponentId { get; set; }
}
