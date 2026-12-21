using Delobytes.App.Backend.Integrations.Application.DTOs;
using Delobytes.App.Backend.Integrations.Application.Models;

namespace Delobytes.App.Backend.Integrations.Application.Interfaces;

/// <summary>
/// Optional capability of a channel client that can report card states (archive, trash, visibility)
/// separately from the full card content. A channel that implements it takes part in the state
/// pass of the products import; one that does not keeps the content-only behaviour.
/// </summary>
public interface IProductStateSource
{
    /// <summary>
    /// Gets the state passes the channel exposes. Every card that still exists in the channel must
    /// appear in at least one of them: the full-set reconciliation deactivates links absent from
    /// all passes after a successful run.
    /// </summary>
    public IReadOnlyList<ProductStateScope> StateScopes { get; }

    /// <summary>
    /// Retrieves one page of card states for the specified scope.
    /// </summary>
    /// <param name="connectionId">Identifier of the Connection to authenticate as.</param>
    /// <param name="scope">Part of the channel's catalogue to walk.</param>
    /// <param name="cursor">Cursor for pagination. Null for the first page.</param>
    /// <param name="limit">Maximum number of states to retrieve.</param>
    /// <param name="ct">Cancellation token.</param>
    public Task<ApiResponse<ProductStatesData>> GetProductStatesAsync(
        Guid connectionId,
        ProductStateScope scope,
        ProductCardsCursor? cursor,
        int limit,
        CancellationToken ct);
}
