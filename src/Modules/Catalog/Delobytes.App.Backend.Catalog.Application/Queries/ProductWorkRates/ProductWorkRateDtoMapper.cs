using Delobytes.App.Backend.Catalog.Domain.Entities;

namespace Delobytes.App.Backend.Catalog.Application.Queries.ProductWorkRates;

/// <summary>
/// Shared mapping of a rate version to the client-facing DTO, so the paged list and the per-product
/// history cannot drift apart when the contract gains a field.
/// </summary>
internal static class ProductWorkRateDtoMapper
{
    /// <summary>
    /// Builds the client-facing row of one rate version.
    /// </summary>
    /// <param name="rate">The version to map; its product and rate navigations are loaded.</param>
    /// <param name="activeVersion">
    /// Currently active wage version of the rate, or null when the rate has none. Null is not an
    /// error: an archived rate keeps its name and reports a zero wage.
    /// </param>
    public static ProductWorkRateDto Map(ProductWorkRate rate, WorkRateVersion? activeVersion)
    {
        return new ProductWorkRateDto
        {
            Id = rate.Id,
            ProductId = rate.ProductId,
            ProductName = rate.Product.Name,
            ProductSku = rate.Product.Sku,
            WorkRateId = rate.WorkRateId,
            WorkRateName = rate.WorkRate.Name,
            WorkRateDailyWage = activeVersion?.DailyWage ?? 0m,
            AssemblyRatePerDay = rate.AssemblyRatePerDay,
            ValidFrom = rate.ValidFrom,
            Status = rate.Status,
            RemovedFrom = rate.RemovedFrom,
            CreatedAt = rate.CreatedAt,
            UpdatedAt = rate.UpdatedAt,
        };
    }
}
