using Delobytes.App.Backend.Contracts.Interfaces;

namespace Delobytes.App.Backend.Finance.Domain.Entities;

/// <summary>
/// A category of periodic expenses of a tenant: the system categories seeded for every tenant plus
/// the categories the tenant creates itself.
/// </summary>
public class PnlExpenseCategory : ITenantScoped, IRowVersionedEntity
{
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the stable code of the category. System categories use fixed codes, custom
    /// ones receive a generated code, so a rename never changes the identity of an entry.
    /// </summary>
    public string Code { get; set; } = default!;

    public string Name { get; set; } = default!;

    /// <summary>
    /// Gets or sets a value indicating whether the category is part of the seeded set. A system
    /// category is never deleted by a tenant.
    /// </summary>
    public bool IsSystem { get; set; }

    public int SortOrder { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    /// <summary>
    /// Gets or sets the row version for optimistic concurrency (PostgreSQL xmin).
    /// </summary>
    public uint RowVersion { get; set; }
}
