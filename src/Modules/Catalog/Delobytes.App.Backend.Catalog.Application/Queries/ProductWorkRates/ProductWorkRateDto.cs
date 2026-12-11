using Delobytes.App.Backend.Catalog.Domain.Enums;

namespace Delobytes.App.Backend.Catalog.Application.Queries.ProductWorkRates;

public record ProductWorkRateDto
{
    public Guid Id { get; init; }
    public Guid ProductId { get; init; }

    /// <summary>Name of the product this version belongs to, so list clients do not need a lookup.</summary>
    public string ProductName { get; init; } = default!;

    /// <summary>SKU of the product this version belongs to; shown next to the name in the list.</summary>
    public string ProductSku { get; init; } = default!;

    public Guid WorkRateId { get; init; }

    /// <summary>
    /// Name of the work rate, so a list client renders the row without fetching the whole rate
    /// catalog. This is the current name of the rate, not a snapshot taken when the version was
    /// created: a rename shows up in historical rows as well.
    /// </summary>
    public string WorkRateName { get; init; } = default!;

    /// <summary>
    /// Daily wage of the rate's currently active version, or zero when the rate has none.
    /// Resolved once per page, in a single batch, so the list carries no N+1 lookups.
    /// </summary>
    public decimal WorkRateDailyWage { get; init; }

    public int AssemblyRatePerDay { get; init; }
    public DateOnly ValidFrom { get; init; }

    /// <summary>
    /// Lifecycle state of this version, serialised as a string: "Active", "Superseded" or "Removed".
    /// </summary>
    public ProductWorkRateStatus Status { get; init; }

    /// <summary>First date on which the version is out of force; null unless removed.</summary>
    public DateOnly? RemovedFrom { get; init; }

    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? UpdatedAt { get; init; }
}
