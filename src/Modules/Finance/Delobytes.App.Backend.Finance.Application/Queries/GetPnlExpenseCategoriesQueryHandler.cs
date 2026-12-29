using Delobytes.App.Backend.Finance.Application.Expenses;
using Delobytes.App.Backend.Finance.Application.Interfaces;
using Delobytes.App.Backend.Finance.Application.Models;
using Delobytes.App.Backend.Finance.Domain.Entities;
using MediatR;

namespace Delobytes.App.Backend.Finance.Application.Queries;

/// <summary>Request for the tenant's periodic expense categories.</summary>
public sealed class GetPnlExpenseCategoriesQuery : IRequest<PnlExpenseCategoryListResponse>
{
}

/// <summary>
/// Handles <see cref="GetPnlExpenseCategoriesQuery"/> and ensures the system categories exist.
/// </summary>
public sealed class GetPnlExpenseCategoriesQueryHandler
    : IRequestHandler<GetPnlExpenseCategoriesQuery, PnlExpenseCategoryListResponse>
{
    private readonly IPnlExpenseStore _store;

    /// <param name="store">Periodic expense store.</param>
    public GetPnlExpenseCategoriesQueryHandler(IPnlExpenseStore store)
    {
        _store = store;
    }

    /// <inheritdoc/>
    public async Task<PnlExpenseCategoryListResponse> Handle(
        GetPnlExpenseCategoriesQuery request,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<PnlExpenseCategory> categories = await _store.GetCategoriesAsync(
            ensureSystemDefaults: true,
            cancellationToken);

        return new PnlExpenseCategoryListResponse
        {
            Items = categories.Select(PnlExpenseViewFactory.ToCategoryView).ToList(),
        };
    }
}
