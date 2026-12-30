namespace Delobytes.App.Backend.Integrations.Contracts.Models;

/// <summary>
/// Normalized periodic expense reported by a marketplace: money that belongs to a period rather
/// than to an order line or a product.
/// </summary>
public record ChannelPeriodExpenseSnapshot
{
    /// <summary>Gets the external document the fact was read from.</summary>
    public FinanceEntrySource Source { get; init; }

    /// <summary>Gets the identity of the report instance the fact belongs to.</summary>
    public string ReportInstanceKey { get; init; } = string.Empty;

    /// <summary>Gets the channel-side identity of the row.</summary>
    public string ExternalEntryId { get; init; } = default!;

    /// <summary>Gets the channel-side unit or campaign identifier, when the channel provides one.</summary>
    public string? UnitNumber { get; init; }

    /// <summary>Gets the stable code of the expense category.</summary>
    public string CategoryCode { get; init; } = default!;

    /// <summary>Gets the absolute amount. The sign is expressed by <see cref="Direction"/>.</summary>
    public decimal Amount { get; init; }

    /// <summary>Gets which way <see cref="Amount"/> moves the result.</summary>
    public FinanceEntryDirection Direction { get; init; }

    public string Currency { get; init; } = default!;

    /// <summary>Gets the date the operation happened per the channel.</summary>
    public DateOnly DocumentDate { get; init; }

    /// <summary>Gets the first day of the reporting period the document covers.</summary>
    public DateOnly PeriodFrom { get; init; }

    /// <summary>Gets the last day of the reporting period the document covers.</summary>
    public DateOnly PeriodTo { get; init; }
}
