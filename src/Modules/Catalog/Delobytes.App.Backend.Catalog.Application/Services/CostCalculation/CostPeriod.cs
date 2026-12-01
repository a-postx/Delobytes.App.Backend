using Delobytes.App.Backend.Catalog.Domain.Enums;

namespace Delobytes.App.Backend.Catalog.Application.Services.CostCalculation;

/// <summary>
/// A continuous stretch of time during which one unit of the product cost the same amount.
/// Periods come from recalculating the cost on every date an input changed, so the history answers
/// "what did a unit cost then" instead of "what the system stored before an edit".
/// </summary>
/// <param name="ValidFrom">First date on which the cost below applied.</param>
/// <param name="ValidTo">First date on which it no longer applied; null while it is in force.</param>
/// <param name="TotalCost">Cost of one unit over the whole period.</param>
/// <param name="Basis">Input that defined the cost in this period.</param>
/// <param name="IsComplete">Whether every input needed by that basis was available.</param>
public sealed record CostPeriod(
    DateOnly ValidFrom,
    DateOnly? ValidTo,
    decimal TotalCost,
    CostBasis Basis,
    bool IsComplete);
