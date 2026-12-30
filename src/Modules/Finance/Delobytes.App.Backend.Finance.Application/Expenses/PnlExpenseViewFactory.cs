using Delobytes.App.Backend.Finance.Application.Models;
using Delobytes.App.Backend.Finance.Domain.Entities;
using Delobytes.App.Backend.Finance.Domain.Enums;

namespace Delobytes.App.Backend.Finance.Application.Expenses;

/// <summary>Maps domain expense records to API views.</summary>
internal static class PnlExpenseViewFactory
{
    public static PnlExpenseCategoryView ToCategoryView(PnlExpenseCategory category)
    {
        return new PnlExpenseCategoryView
        {
            Id = category.Id,
            Code = category.Code,
            Name = category.Name,
            IsSystem = category.IsSystem,
            SortOrder = category.SortOrder,
        };
    }

    public static PnlExpenseEntryView ToEntryView(
        PnlExpenseEntry entry,
        PnlExpenseCategory? category,
        decimal? amountInRange = null)
    {
        return new PnlExpenseEntryView
        {
            Id = entry.Id,
            CategoryId = entry.CategoryId,
            CategoryName = category?.Name ?? "Без категории",
            ChannelId = entry.ChannelId,
            Amount = entry.Amount,
            Direction = entry.Direction,
            Currency = entry.Currency,
            DocumentDate = entry.DocumentDate,
            PeriodFrom = entry.PeriodFrom,
            PeriodTo = entry.PeriodTo,
            Source = entry.Source,
            UnitNumber = entry.UnitNumber,
            Description = entry.Description,
            AmountInRange = amountInRange ?? (entry.Direction == PnlEntryDirection.Expense
                ? entry.Amount
                : -entry.Amount),
            CreatedAt = entry.CreatedAt,
            UpdatedAt = entry.UpdatedAt,
        };
    }
}
