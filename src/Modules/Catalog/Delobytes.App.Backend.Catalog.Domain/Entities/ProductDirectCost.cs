using Delobytes.App.Backend.Contracts.Interfaces;

namespace Delobytes.App.Backend.Catalog.Domain.Entities;

/// <summary>
/// Versioned single-figure product cost. A version is in force over <c>[ValidFrom, ValidTo)</c>,
/// so the figure that applied on any past date stays reproducible after the user enters a new one.
/// A product may carry both cost versions and a composition, but never for the same date: the
/// write paths close one basis before opening the other.
/// </summary>
public class ProductDirectCost : ITenantScoped, IAuditableEntity, IRowVersionedEntity
{
    public Guid Id { get; set; }

    public Guid ProductId { get; set; }

    /// <summary>
    /// Full cost of one finished unit, labour included. Nothing is added to it during calculation,
    /// which is what makes it an alternative to the component basis rather than a part of it.
    /// </summary>
    public decimal AmountPerUnit { get; set; }

    /// <summary>First date on which this figure applies.</summary>
    public DateOnly ValidFrom { get; set; }

    /// <summary>
    /// First date on which this figure no longer applies; null while it is still in force.
    /// Closing rather than deleting keeps the figure for every earlier date.
    /// </summary>
    public DateOnly? ValidTo { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? CreatedByUserId { get; set; }

    public Guid? UpdatedByUserId { get; set; }

    public uint RowVersion { get; set; }

    public Product Product { get; set; } = default!;

    /// <summary>
    /// Returns a value indicating whether this version is in force on <paramref name="asOf"/>.
    /// The repository query implements the same rule in SQL; both must stay in step.
    /// </summary>
    /// <param name="asOf">Date the figure is resolved for.</param>
    /// <returns>True when the version covers the date.</returns>
    public bool IsEffectiveAt(DateOnly asOf)
    {
        return ValidFrom <= asOf && (ValidTo == null || asOf < ValidTo);
    }

    /// <summary>
    /// Dates the moment this version stops being in force. Closing on or before <see cref="ValidFrom"/>
    /// produces an empty interval rather than an inverted one, exactly as <see cref="BomLine.CloseAt"/>.
    /// </summary>
    /// <param name="date">First date on which the version is no longer in force.</param>
    public void CloseAt(DateOnly date)
    {
        ValidTo = date > ValidFrom ? date : ValidFrom;
    }
}
