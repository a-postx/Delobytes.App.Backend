using Delobytes.App.Backend.Contracts.Catalog;
using Delobytes.App.Backend.Contracts.Interfaces;

namespace Delobytes.App.Backend.Catalog.Domain.Entities;

/// <summary>
/// Represents the link between a product and a sales channel with channel-specific data.
/// </summary>
public class ChannelProduct : ITenantScoped
{
    /// <summary>
    /// Gets or sets the channel product unique identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the product identifier.
    /// </summary>
    public Guid ProductId { get; set; }

    /// <summary>
    /// Gets or sets the channel identifier.
    /// </summary>
    public Guid ChannelId { get; set; }

    /// <summary>
    /// Gets or sets the external product identifier in the marketplace/channel system.
    /// </summary>
    public string ExternalProductId { get; set; } = default!;

    /// <summary>
    /// Gets or sets the seller's own article for this card as the channel reports it
    /// (<c>vendorCode</c> for Wildberries, <c>offer_id</c> for Ozon). It is the channel's copy, not
    /// a mirror of <see cref="Product.Sku"/>: the import writes it unconditionally on every sync,
    /// while the internal SKU is user-editable and independent.
    /// </summary>
    public string? ExternalSku { get; set; }

    /// <summary>
    /// Gets or sets the product name as the channel reports it. Channel-owned data: refreshed on
    /// every import and read-only in the UI. The canonical name is <see cref="Product.Name"/>.
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// Gets or sets the product description as the channel reports it. Channel-owned data:
    /// refreshed on every import and read-only in the UI. The canonical description is
    /// <see cref="Product.Description"/>.
    /// </summary>
    public string? Description { get; set; }

    /// <summary>
    /// Gets or sets channel-specific data as JSON string: the card's own fields plus its
    /// normalised photo gallery, as the channel reported them on the last import.
    /// </summary>
    /// <remarks>
    /// The import compares this string with the incoming one to decide whether a card changed, so
    /// it must hold only values that move when the seller edits the card. A marketplace timestamp
    /// here would mark every card of every run as updated.
    /// </remarks>
    public string? ChannelSpecificData { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the card still exists in the channel's catalogue,
    /// as the last import observed it. Technical, channel-owned state: it is written only by the
    /// import and never reflects a user decision, which lives in <see cref="Product.Status"/>.
    /// </summary>
    /// <remarks>
    /// Not a product visibility flag and not a card status: a card in the channel's archive or
    /// trash still exists, and its state is reported by <see cref="Status"/>. Archiving a product
    /// deliberately leaves this alone: the card remains listed in the channel after the user hides
    /// the product in the catalogue, and deactivating it here would conflate the two.
    /// </remarks>
    public bool IsActive { get; set; }

    /// <summary>
    /// Gets or sets the card's lifecycle status in the channel, normalised across marketplaces.
    /// Written by the import from the channel's own report; not the catalogue product status.
    /// </summary>
    public ChannelProductStatus Status { get; set; } = ChannelProductStatus.Unknown;

    /// <summary>
    /// Gets or sets the status value in the channel's native form, kept for diagnostics and UI
    /// tooltips. Not interpreted by the application.
    /// </summary>
    public string? ExternalStatus { get; set; }

    /// <summary>
    /// Gets or sets the date and time when the product was last synced with the channel.
    /// </summary>
    public DateTimeOffset? LastSyncedAt { get; set; }

    /// <summary>
    /// Gets or sets the date and time when the channel product was created.
    /// </summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>
    /// Gets or sets the barcodes this channel reports for the card. Channel-owned data: replaced
    /// as a whole by every import, and never promoted to <see cref="Product.Barcodes"/> once the
    /// product exists.
    /// </summary>
    public ICollection<ChannelProductBarcode> Barcodes { get; set; } = new List<ChannelProductBarcode>();

    /// <summary>
    /// Gets or sets the photos this channel reports for the card. Channel-owned data: replaced as a
    /// whole by every import, and never promoted to <see cref="Product.Photos"/> after creation.
    /// </summary>
    public ICollection<ChannelProductPhoto> Photos { get; set; } = new List<ChannelProductPhoto>();

    /// <summary>
    /// Gets or sets the date and time when the channel product was last updated.
    /// </summary>
    public DateTimeOffset? UpdatedAt { get; set; }

    /// <summary>
    /// Navigation property: the product.
    /// </summary>
    public Product Product { get; set; } = default!;

    /// <summary>
    /// Navigation property: the channel.
    /// </summary>
    public Channel Channel { get; set; } = default!;

    /// <summary>
    /// Refreshes the channel-owned card fields from the latest import and reactivates the link.
    /// </summary>
    /// <param name="name">Trimmed card name.</param>
    /// <param name="description">Trimmed card description.</param>
    /// <param name="externalSku">Trimmed seller's article.</param>
    /// <param name="channelSpecificData">Channel-specific payload.</param>
    /// <param name="now">Time of the import.</param>
    /// <returns><see langword="true"/> when a stored value changed.</returns>
    public bool SynchronizeCard(
        string? name,
        string? description,
        string? externalSku,
        string? channelSpecificData,
        DateTimeOffset now)
    {
        bool hasChanges = false;

        if (!string.Equals(Name, name, StringComparison.Ordinal))
        {
            Name = name;
            hasChanges = true;
        }

        if (!string.Equals(Description, description, StringComparison.Ordinal))
        {
            Description = description;
            hasChanges = true;
        }

        if (!string.Equals(ExternalSku, externalSku, StringComparison.Ordinal))
        {
            ExternalSku = externalSku;
            hasChanges = true;
        }

        if (!string.Equals(ChannelSpecificData, channelSpecificData, StringComparison.Ordinal))
        {
            ChannelSpecificData = channelSpecificData;
            hasChanges = true;
        }

        // Reactivation is unconditional: the card is in the listing, so the link is live again.
        if (!IsActive)
        {
            IsActive = true;
            hasChanges = true;
        }

        if (Status != ChannelProductStatus.Active)
        {
            Status = ChannelProductStatus.Active;
            hasChanges = true;
        }

        if (ExternalStatus != null)
        {
            ExternalStatus = null;
            hasChanges = true;
        }

        LastSyncedAt = now;

        return hasChanges;
    }

    /// <summary>
    /// Replaces the barcodes the channel reports for the card with <paramref name="barcodes"/>:
    /// values the channel no longer reports are removed, the rest are added. An empty incoming set
    /// is read as "the channel said nothing", not "the channel dropped every barcode", and leaves
    /// the stored set untouched.
    /// </summary>
    /// <param name="barcodes">Normalised barcodes of the card.</param>
    /// <param name="barcodeType">Type the channel reports for its barcodes.</param>
    /// <param name="now">Time of the import.</param>
    /// <returns><see langword="true"/> when a row was added or removed.</returns>
    public bool ReplaceBarcodes(IReadOnlyList<string> barcodes, string barcodeType, DateTimeOffset now)
    {
        HashSet<string> newValues = barcodes.ToHashSet(StringComparer.Ordinal);

        if (newValues.Count == 0)
        {
            return false;
        }

        bool hasChanges = false;

        foreach (ChannelProductBarcode existing in Barcodes.ToList())
        {
            if (!newValues.Contains(existing.Value))
            {
                Barcodes.Remove(existing);
                hasChanges = true;
            }
        }

        HashSet<string> storedValues = Barcodes
            .Select(barcode => barcode.Value)
            .ToHashSet(StringComparer.Ordinal);

        foreach (string barcodeValue in newValues)
        {
            if (storedValues.Contains(barcodeValue))
            {
                continue;
            }

            Barcodes.Add(new ChannelProductBarcode
            {
                ChannelProductId = Id,
                Value = barcodeValue,
                Type = barcodeType,
                CreatedAt = now,
            });

            hasChanges = true;
        }

        return hasChanges;
    }
}
