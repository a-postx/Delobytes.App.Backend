using Delobytes.App.Backend.Contracts.Accounting;
using Delobytes.App.Backend.Finance.Application.Expenses;
using Delobytes.App.Backend.Finance.Application.Interfaces;
using Delobytes.App.Backend.Finance.Application.Models;
using Delobytes.App.Backend.Finance.Domain.Entities;
using MediatR;

namespace Delobytes.App.Backend.Finance.Application.Queries;

/// <summary>Request for the periodic expenses overlapping a reporting range.</summary>
public sealed class GetPnlExpensesQuery : IRequest<PnlExpenseListResponse>
{
    public const int DefaultPageSize = 100;
    public const int MaxPageSize = 500;

    public DateOnly From { get; set; }

    public DateOnly To { get; set; }

    public Guid? ChannelId { get; set; }

    public Guid? CategoryId { get; set; }

    public int Page { get; set; } = 1;

    public int PageSize { get; set; } = DefaultPageSize;
}

/// <summary>
/// Handles <see cref="GetPnlExpensesQuery"/>: lists one page of overlapping entries and reports
/// the share of each amount that belongs to the requested range and the full-range total.
/// </summary>
public sealed class GetPnlExpensesQueryHandler
    : IRequestHandler<GetPnlExpensesQuery, PnlExpenseListResponse>
{
    private readonly IPnlExpenseStore _store;
    private readonly ITenantSettingsProvider _settingsProvider;

    /// <param name="store">Periodic expense store.</param>
    /// <param name="settingsProvider">Tenant accounting settings provider.</param>
    public GetPnlExpensesQueryHandler(
        IPnlExpenseStore store,
        ITenantSettingsProvider settingsProvider)
    {
        _store = store;
        _settingsProvider = settingsProvider;
    }

    /// <inheritdoc/>
    public async Task<PnlExpenseListResponse> Handle(
        GetPnlExpensesQuery request,
        CancellationToken cancellationToken)
    {
        TenantAccountingSettings settings =
            await _settingsProvider.GetAccountingSettingsAsync(cancellationToken);

        int page = request.Page < 1 ? 1 : request.Page;
        int pageSize = request.PageSize < 1
            ? GetPnlExpensesQuery.DefaultPageSize
            : Math.Min(request.PageSize, GetPnlExpensesQuery.MaxPageSize);
        long skipLong = ((long)page - 1) * pageSize;
        int skip = skipLong > int.MaxValue ? int.MaxValue : (int)skipLong;

        PnlExpenseEntryPage entryPage = await _store.ListEntriesAsync(
            request.From,
            request.To,
            request.ChannelId,
            request.CategoryId,
            settings.Currency,
            skip,
            pageSize,
            cancellationToken);

        Dictionary<Guid, PnlExpenseCategory> categoriesById = new();

        if (entryPage.Items.Count > 0)
        {
            IReadOnlyList<PnlExpenseCategory> categories = await _store.GetCategoriesAsync(
                ensureSystemDefaults: false,
                cancellationToken);
            categoriesById = categories.ToDictionary(category => category.Id);
        }

        List<PnlExpenseEntryView> items = entryPage.Items
            .Select(entry => PnlExpenseViewFactory.ToEntryView(
                entry,
                categoriesById.GetValueOrDefault(entry.CategoryId),
                PnlExpenseCalculator.EffectiveCost(entry, request.From, request.To)))
            .ToList();

        IReadOnlyList<PnlExpenseCategoryAmount> amounts = await _store.SumCurrentByCategoryAsync(
            request.From,
            request.To,
            request.ChannelId,
            request.CategoryId,
            settings.Currency,
            cancellationToken);

        Dictionary<Guid, decimal> exactAmounts = new();

        foreach (PnlExpenseCategoryAmount amount in amounts)
        {
            exactAmounts[amount.CategoryId] = amount.Amount;
        }

        PnlExpensePeriodTotal total = PnlExpenseCalculator.BuildTotal(
            exactAmounts,
            new Dictionary<Guid, PnlExpenseCategory>());

        return new PnlExpenseListResponse
        {
            Items = items,
            TotalAmount = total.Amount,
            TotalCount = entryPage.TotalCount,
            Page = page,
            PageSize = pageSize,
            Currency = settings.Currency,
            From = request.From,
            To = request.To,
        };
    }
}
