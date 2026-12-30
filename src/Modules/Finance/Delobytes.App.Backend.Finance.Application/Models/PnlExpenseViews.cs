using Delobytes.App.Backend.Finance.Domain.Enums;

namespace Delobytes.App.Backend.Finance.Application.Models;

/// <summary>
/// One category of periodic expenses.
/// </summary>
public sealed class PnlExpenseCategoryView
{
    public Guid Id { get; set; }

    public string Code { get; set; } = default!;

    public string Name { get; set; } = default!;

    public bool IsSystem { get; set; }

    public int SortOrder { get; set; }
}

/// <summary>
/// Response with the tenant's categories of periodic expenses.
/// </summary>
public sealed class PnlExpenseCategoryListResponse
{
    public List<PnlExpenseCategoryView> Items { get; set; } = new();
}

/// <summary>
/// One periodic expense entry as the API exposes it.
/// </summary>
public sealed class PnlExpenseEntryView
{
    public Guid Id { get; set; }

    public Guid CategoryId { get; set; }

    public string CategoryName { get; set; } = default!;

    public Guid? ChannelId { get; set; }

    public decimal Amount { get; set; }

    public PnlEntryDirection Direction { get; set; }

    public string Currency { get; set; } = default!;

    public DateOnly DocumentDate { get; set; }

    public DateOnly PeriodFrom { get; set; }

    public DateOnly PeriodTo { get; set; }

    public PnlExpenseSource Source { get; set; }

    public string? UnitNumber { get; set; }

    public string? Description { get; set; }

    /// <summary>
    /// Gets or sets the part of the amount that falls inside the requested reporting range, in the
    /// reporting currency. Equals <see cref="Amount"/> for a full-period create or update answer.
    /// </summary>
    public decimal AmountInRange { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }
}

/// <summary>
/// Periodic expenses of a range with their total in the reporting currency.
/// </summary>
public sealed class PnlExpenseListResponse
{
    public List<PnlExpenseEntryView> Items { get; set; } = new();

    public decimal TotalAmount { get; set; }

    public int TotalCount { get; set; }

    public int Page { get; set; }

    public int PageSize { get; set; }

    public string Currency { get; set; } = default!;

    public DateOnly From { get; set; }

    public DateOnly To { get; set; }
}

/// <summary>
/// Outcome of updating or deleting a periodic expense entry.
/// </summary>
public sealed class PnlExpenseMutationResult
{
    public bool NotFound { get; set; }

    public PnlExpenseEntryView? Entry { get; set; }
}
