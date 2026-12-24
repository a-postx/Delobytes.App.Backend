// Layer rule: the domain holds entity invariants and pure calculations over entities and enums.
// No I/O, repositories, clocks or external contract models live here. Orchestration, persistence,
// mapping of external payloads and user-facing messages belong to the application layer.
namespace Delobytes.App.Backend.Catalog.Domain;

/// <summary>
/// Known barcode symbologies used by <see cref="Entities.ProductBarcode.Type"/>.
/// Free text on purpose: a further symbology reaches the same field without a schema change.
/// </summary>
public static class BarcodeTypes
{
    /// <summary>EAN-13, the symbology printed on a retail product label.</summary>
    public const string Ean13 = "EAN13";
}
