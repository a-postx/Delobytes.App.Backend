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
    public DateOnly From { get; set; }

    public DateOnly To { get; set; }

    public Guid? ChannelId { get; set; }

    public Guid? CategoryId { get; set; }
}

/// <summary>
/// Handles <see cref="GetPnlExpensesQuery"/>: lists overlapping entries and reports the share of
/// each amount that belongs to the requested range.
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

        IReadOnlyList<PnlExpenseEntry> entries = await _store.ListEntriesAsync(
            request.From,
            request.To,
            request.ChannelId,
            request.CategoryId,
            settings.Currency,
            cancellationToken);

        IReadOnlyList<PnlExpenseCategory> categories = await _store.GetCategoriesAsync(
            ensureSystemDefaults: false,
            cancellationToken);

        Dictionary<Guid, PnlExpenseCategory> categoriesById = categories.ToDictionary(category => category.Id);

        List<PnlExpenseEntryView> items = entries
            .Select(entry => PnlExpenseViewFactory.ToEntryView(
                entry,
                categoriesById.GetValueOrDefault(entry.CategoryId),
                PnlExpenseCalculator.EffectiveCost(entry, request.From, request.To)))
            .ToList();

        return new PnlExpenseListResponse
        {
            Items = items,
            TotalAmount = Math.Round(items.Sum(item => item.AmountInRange), 2, MidpointRounding.AwayFromZero),
            Currency = settings.Currency,
            From = request.From,
            To = request.To,
        };
    }
}
