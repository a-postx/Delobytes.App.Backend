using Delobytes.App.Backend.Catalog.Application.Interfaces;
using Delobytes.App.Backend.Catalog.Domain;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Integrations.Contracts.Models;

namespace Delobytes.App.Backend.Catalog.Application.Products;

/// <summary>
/// The single place that writes a card onto a channel-product link: create/link use it to build the
/// link, the update path uses it to refresh one.
/// </summary>
/// <remarks>
/// Only channel-owned data is written here. A product's canonical fields, canonical barcodes and
/// canonical gallery belong to the operator once the product exists; the one product-level write
/// the update path performs is the missing canonical packing unit, which no later import could add
/// otherwise.
/// </remarks>
public class ChannelProductUpserter
{
    private readonly IProductImportStore _store;

    /// <summary>
    /// Initializes a new instance of the <see cref="ChannelProductUpserter"/> class.
    /// </summary>
    /// <param name="store">Persistence port of the import.</param>
    public ChannelProductUpserter(IProductImportStore store)
    {
        _store = store;
    }

    /// <summary>
    /// Stages a new link between the product and the channel and fills it with the card's data.
    /// </summary>
    /// <param name="product">Tracked product the card belongs to.</param>
    /// <param name="card">Card of the channel.</param>
    /// <param name="channelId">Channel the card belongs to.</param>
    /// <param name="barcodes">Normalised barcodes of the card.</param>
    /// <param name="now">Time of the import.</param>
    /// <returns>The staged link.</returns>
    public ChannelProduct Create(
        Product product,
        ChannelProductCard card,
        Guid channelId,
        IReadOnlyList<string> barcodes,
        DateTimeOffset now)
    {
        ChannelProduct link = new ChannelProduct
        {
            ProductId = product.Id,

            // Assigned explicitly: the import reads the product of the link later, and relying on
            // the change tracker to fix the navigation up would make that read depend on how the
            // entity was staged.
            Product = product,
            ChannelId = channelId,
            ExternalProductId = card.ExternalProductId,
            CreatedAt = now,
        };

        _store.AddChannelProduct(link);
        SynchronizeFromCard(link, card, barcodes, now);

        return link;
    }

    /// <summary>
    /// Refreshes an existing link with the card's data and reports whether anything changed.
    /// </summary>
    /// <param name="link">Tracked link of the card.</param>
    /// <param name="card">Card of the channel.</param>
    /// <param name="barcodes">Normalised barcodes of the card.</param>
    /// <param name="now">Time of the import.</param>
    /// <returns>True when a stored value changed.</returns>
    public bool RefreshExisting(ChannelProduct link, ChannelProductCard card, IReadOnlyList<string> barcodes, DateTimeOffset now)
    {
        bool hasChanges = SynchronizeFromCard(link, card, barcodes, now);

        if (hasChanges)
        {
            link.UpdatedAt = now;
        }

        return hasChanges;
    }

    private bool SynchronizeFromCard(ChannelProduct link, ChannelProductCard card, IReadOnlyList<string> barcodes, DateTimeOffset now)
    {
        bool cardChanged = link.SynchronizeCard(
            ProductCardNormalizer.TrimName(card.Name),
            ProductCardNormalizer.TrimDescription(card.Description),
            ProductCardNormalizer.TrimOfferId(card.OfferId),
            card.ChannelSpecificData,
            now);

        // A full replacement, not an accumulation: the card's barcode set is owned by the channel, so
        // a value it stopped reporting is stale here even though the product may still carry it
        // canonically. The two sets are allowed to disagree — the canonical one is the catalogue's
        // identity for the product, this one is a copy of what the channel currently says.
        bool barcodesReplaced = ReplaceChannelBarcodes(
            link,
            barcodes,
            ProductCardNormalizer.ResolveBarcodeType(card),
            now);

        PackingDimensions dimensions = ToPackingDimensions(card);

        bool channelUnitSynchronized = link.Product.TrySynchronizeChannelPackingUnit(
            link.ChannelId,
            dimensions,
            now);

        // A product created from a card without dimensions would otherwise never gain a canonical
        // unit, because product-level fields are not rewritten by later imports. This is the one
        // product-level write the update path performs, and it happens at most once.
        bool canonicalUnitAdded = link.Product.TryAddCanonicalPackingUnit(dimensions, now);

        return cardChanged || barcodesReplaced || channelUnitSynchronized || canonicalUnitAdded;
    }

    private bool ReplaceChannelBarcodes(
        ChannelProduct link,
        IReadOnlyList<string> barcodes,
        string barcodeType,
        DateTimeOffset now)
    {
        HashSet<ChannelProductBarcode> before = link.Barcodes.ToHashSet();

        if (!link.ReplaceBarcodes(barcodes, barcodeType, now))
        {
            return false;
        }

        foreach (ChannelProductBarcode removed in before.Except(link.Barcodes))
        {
            _store.RemoveChannelProductBarcode(removed);
        }

        foreach (ChannelProductBarcode added in link.Barcodes.Except(before))
        {
            _store.AddChannelProductBarcode(added);
        }

        return true;
    }

    private static PackingDimensions ToPackingDimensions(ChannelProductCard card)
    {
        return new PackingDimensions(
            card.LengthCm ?? 0m,
            card.WidthCm ?? 0m,
            card.HeightCm ?? 0m,
            card.WeightKg);
    }
}
