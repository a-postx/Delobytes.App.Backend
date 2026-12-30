using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Finance.Domain.Enums;

namespace Delobytes.App.Backend.Finance.Domain.Entities;

/// <summary>
/// A periodic expense of a tenant: storage, advertising, rent or another cost that belongs to a
/// period rather than to an order line or a product. Unlike <see cref="PnlEntry"/> it is not
/// attributed to a sale; the P&amp;L shows it as a separate block.
/// </summary>
public class PnlExpenseEntry : ITenantScoped, IRowVersionedEntity
{
    public Guid Id { get; set; }

    public Guid CategoryId { get; set; }

    /// <summary>
    /// Gets or sets the channel the expense belongs to, or null when it cannot be tied to a
    /// channel at all (for example office rent).
    /// </summary>
    public Guid? ChannelId { get; set; }

    /// <summary>
    /// Gets or sets the absolute amount; the sign is carried by <see cref="Direction"/>.
    /// </summary>
    public decimal Amount { get; set; }

    public PnlEntryDirection Direction { get; set; } = PnlEntryDirection.Expense;

    public string Currency { get; set; } = default!;

    /// <summary>
    /// Gets or sets the date the expense document was issued.
    /// </summary>
    public DateOnly DocumentDate { get; set; }

    /// <summary>
    /// Gets or sets the first day of the period the expense relates to, inclusive.
    /// </summary>
    public DateOnly PeriodFrom { get; set; }

    /// <summary>
    /// Gets or sets the last day of the period the expense relates to, inclusive.
    /// </summary>
    public DateOnly PeriodTo { get; set; }

    public PnlExpenseSource Source { get; set; } = PnlExpenseSource.Manual;

    /// <summary>
    /// Gets or sets the channel-side identity for an imported expense. Null for a manual entry.
    /// </summary>
    public string? ExternalEntryId { get; set; }

    /// <summary>
    /// Gets or sets the identity of the report instance an imported expense came from. Null for a
    /// manual entry.
    /// </summary>
    public string? ReportInstanceKey { get; set; }

    /// <summary>
    /// Gets or sets the channel-side unit number, such as an Ozon advertising campaign identifier.
    /// </summary>
    public string? UnitNumber { get; set; }

    public string? Description { get; set; }

    public Guid? CreatedByUserId { get; set; }

    public Guid? UpdatedByUserId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    /// <summary>
    /// Gets or sets the identifier of the entry that replaced this one when a newer report instance
    /// repeated the same fact. A non-null value excludes the row from the aggregate.
    /// </summary>
    public Guid? SupersededByEntryId { get; set; }

    public DateTimeOffset? SupersededAt { get; set; }

    /// <summary>
    /// Gets or sets the row version for optimistic concurrency (PostgreSQL xmin).
    /// </summary>
    public uint RowVersion { get; set; }
}
