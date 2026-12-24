using Delobytes.App.Backend.Catalog.Domain.Enums;
using Delobytes.App.Backend.Contracts.Interfaces;

// Layer rule: the domain holds entity invariants and pure calculations over entities and enums.
// No I/O, repositories, clocks or external contract models live here. Orchestration, persistence,
// mapping of external payloads and user-facing messages belong to the application layer.
namespace Delobytes.App.Backend.Catalog.Domain.Entities;

/// <summary>
/// Represents a product in the catalog.
/// </summary>
public class Product : ITenantScoped, IAuditableEntity, IRowVersionedEntity
{
    public Guid Id { get; set; }

    /// <summary>
    /// Immutable code assigned from the default numbering scheme when the product is created.
    /// Never part of a create or update payload.
    /// </summary>
    public string Code { get; set; } = default!;

    /// <summary>Internal SKU code.</summary>
    public string Sku { get; set; } = default!;

    public string Name { get; set; } = default!;

    public string? Description { get; set; }

    public ProductStatus Status { get; private set; } = ProductStatus.Active;

    /// <summary>
    /// Gets or sets the source from which this product was created.
    /// </summary>
    public CreationSource CreationSource { get; set; } = CreationSource.Manual;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? CreatedByUserId { get; set; }

    public Guid? UpdatedByUserId { get; set; }

    public DateTimeOffset? ArchivedAt { get; private set; }

    public uint RowVersion { get; set; }

    /// <summary>Set when deletion is requested; cleared on restore or completion.</summary>
    public DateTimeOffset? DeletionRequestedAt { get; private set; }

    public DateTimeOffset? DeletedAt { get; private set; }

    public ICollection<ChannelProduct> ChannelProducts { get; set; } = new List<ChannelProduct>();

    public ICollection<BomLine> BomLines { get; set; } = new List<BomLine>();

    public ICollection<ProductWorkRate> ProductWorkRates { get; set; } = new List<ProductWorkRate>();

    public ICollection<ProductDirectCost> DirectCosts { get; set; } = new List<ProductDirectCost>();

    public ICollection<PackingUnit> PackingUnits { get; set; } = new List<PackingUnit>();

    public ICollection<ProductBarcode> Barcodes { get; set; } = new List<ProductBarcode>();

    public ICollection<ProductPhoto> Photos { get; set; } = new List<ProductPhoto>();

    /// <summary>
    /// Moves the product to <see cref="ProductStatus.Archived"/>. A repeated archive is a no-op and
    /// keeps the original <see cref="ArchivedAt"/>; an archived product leaves any pending deletion
    /// check behind, because it is no longer waiting to be deleted.
    /// </summary>
    /// <param name="now">Time of the archive.</param>
    /// <returns><see langword="true"/> when the state changed.</returns>
    public bool TryArchive(DateTimeOffset now)
    {
        if (Status == ProductStatus.Deleted || Status == ProductStatus.Archived)
        {
            return false;
        }

        Status = ProductStatus.Archived;
        ArchivedAt = now;
        DeletionRequestedAt = null;
        return true;
    }

    /// <summary>
    /// Returns an archived product, or one whose deletion was cancelled, to the active catalogue.
    /// </summary>
    /// <returns><see langword="true"/> when the state changed.</returns>
    public bool TryRestore()
    {
        if (Status != ProductStatus.Archived && Status != ProductStatus.DeletionFailed)
        {
            return false;
        }

        Status = ProductStatus.Active;
        ArchivedAt = null;
        DeletionRequestedAt = null;
        return true;
    }

    /// <summary>
    /// Marks the product as waiting for the Sales-side orders check.
    /// </summary>
    /// <param name="now">Time of the request.</param>
    /// <returns><see langword="true"/> when the state changed.</returns>
    public bool TryRequestDeletion(DateTimeOffset now)
    {
        if (Status == ProductStatus.Deleted || Status == ProductStatus.DeletionPending)
        {
            return false;
        }

        Status = ProductStatus.DeletionPending;
        DeletionRequestedAt = now;
        return true;
    }

    /// <summary>
    /// Soft-deletes the product. <see cref="DeletionRequestedAt"/> is kept as the audit trail of the
    /// request that led here.
    /// </summary>
    /// <param name="now">Time of the deletion.</param>
    /// <returns><see langword="true"/> when the state changed.</returns>
    public bool TryCompleteDeletion(DateTimeOffset now)
    {
        if (Status == ProductStatus.Deleted)
        {
            return false;
        }

        Status = ProductStatus.Deleted;
        DeletedAt = now;
        return true;
    }

    /// <summary>
    /// Cancels a pending deletion because the product still has orders.
    /// </summary>
    /// <returns><see langword="true"/> when the state changed.</returns>
    public bool TryFailDeletion()
    {
        if (Status != ProductStatus.DeletionPending)
        {
            return false;
        }

        Status = ProductStatus.DeletionFailed;
        DeletionRequestedAt = null;
        return true;
    }

    /// <summary>
    /// Creates the canonical packing unit when the product has none and the dimensions are usable.
    /// An existing canonical unit is never touched: it is the catalogue's own value, written once.
    /// </summary>
    /// <param name="dimensions">Dimensions reported by the channel.</param>
    /// <param name="now">Time of the import.</param>
    /// <returns><see langword="true"/> when a row was added.</returns>
    public bool TryAddCanonicalPackingUnit(PackingDimensions dimensions, DateTimeOffset now)
    {
        if (!dimensions.IsUsable)
        {
            return false;
        }

        // Any canonical row, active or not, occupies the filtered unique index.
        if (PackingUnits.Any(unit => unit.ChannelId == null))
        {
            return false;
        }

        PackingUnits.Add(CreatePackingUnit(channelId: null, dimensions, now));
        return true;
    }

    /// <summary>
    /// Creates or refreshes the packing unit this channel reports. The canonical row is left alone.
    /// </summary>
    /// <param name="channelId">Channel the unit belongs to.</param>
    /// <param name="dimensions">Dimensions reported by the channel.</param>
    /// <param name="now">Time of the import.</param>
    /// <returns><see langword="true"/> when a row was created or changed.</returns>
    public bool TrySynchronizeChannelPackingUnit(Guid channelId, PackingDimensions dimensions, DateTimeOffset now)
    {
        if (!dimensions.IsUsable)
        {
            return false;
        }

        // Matched by channel regardless of IsActive: the unique index on (ProductId, ChannelId) does
        // not filter inactivity, so a new row would collide with a deactivated one.
        PackingUnit? existing = PackingUnits.FirstOrDefault(unit => unit.ChannelId == channelId);

        if (existing == null)
        {
            PackingUnits.Add(CreatePackingUnit(channelId, dimensions, now));
            return true;
        }

        bool hasChanges = false;

        if (existing.LengthCm != dimensions.LengthCm)
        {
            existing.LengthCm = dimensions.LengthCm;
            hasChanges = true;
        }

        if (existing.WidthCm != dimensions.WidthCm)
        {
            existing.WidthCm = dimensions.WidthCm;
            hasChanges = true;
        }

        if (existing.HeightCm != dimensions.HeightCm)
        {
            existing.HeightCm = dimensions.HeightCm;
            hasChanges = true;
        }

        if (existing.WeightKg != dimensions.WeightKg)
        {
            existing.WeightKg = dimensions.WeightKg;
            hasChanges = true;
        }

        if (!existing.IsActive)
        {
            existing.IsActive = true;
            hasChanges = true;
        }

        if (hasChanges)
        {
            existing.UpdatedAt = now;
        }

        return hasChanges;
    }

    /// <summary>
    /// Gives the product its canonical barcodes. Only values the caller has already verified as free
    /// are passed; the first one is marked default.
    /// </summary>
    /// <param name="barcodes">Available barcode values in the order reported by the channel.</param>
    /// <returns>The rows added to the canonical set.</returns>
    public IReadOnlyList<ProductBarcode> AssignCanonicalBarcodes(IReadOnlyList<string> barcodes)
    {
        List<ProductBarcode> added = new List<ProductBarcode>(barcodes.Count);

        foreach (string barcodeValue in barcodes)
        {
            ProductBarcode barcode = new ProductBarcode
            {
                ProductId = Id,
                Value = barcodeValue,
                IsDefault = added.Count == 0,
            };

            Barcodes.Add(barcode);
            added.Add(barcode);
        }

        return added;
    }

    private PackingUnit CreatePackingUnit(Guid? channelId, PackingDimensions dimensions, DateTimeOffset now)
    {
        return new PackingUnit
        {
            ProductId = Id,
            ChannelId = channelId,
            LengthCm = dimensions.LengthCm,
            WidthCm = dimensions.WidthCm,
            HeightCm = dimensions.HeightCm,
            WeightKg = dimensions.WeightKg,
            IsActive = true,
            CreatedAt = now,
        };
    }
}
