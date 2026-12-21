using Delobytes.App.Backend.Integrations.Application.DTOs;
using Delobytes.App.Backend.Integrations.Contracts.Models;

namespace Delobytes.App.Backend.Integrations.Application.Models;

/// <summary>
/// Channel-neutral page of product card states returned by
/// <see cref="Interfaces.IProductStateSource"/>.
/// </summary>
public class ProductStatesData
{
    /// <summary>
    /// Gets or sets the card states retrieved for this page.
    /// </summary>
    public List<ChannelProductState> States { get; set; } = new();

    /// <summary>
    /// Gets or sets the cursor for the next page. Null if this is the last page.
    /// </summary>
    public ProductCardsCursor? NextCursor { get; set; }

    /// <summary>
    /// Gets or sets the total count of states available, where the source reports one.
    /// </summary>
    public int TotalCount { get; set; }
}
