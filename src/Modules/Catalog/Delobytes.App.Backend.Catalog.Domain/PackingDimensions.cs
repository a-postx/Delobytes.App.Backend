namespace Delobytes.App.Backend.Catalog.Domain;

/// <summary>
/// Outer dimensions and gross weight of one packed product unit, as reported by a channel.
/// Kept as a separate value so the domain never depends on a channel contract model.
/// </summary>
/// <param name="LengthCm">Outer length in cm.</param>
/// <param name="WidthCm">Outer width in cm.</param>
/// <param name="HeightCm">Outer height in cm.</param>
/// <param name="WeightKg">Gross weight in kg, when reported.</param>
public sealed record PackingDimensions(
    decimal LengthCm,
    decimal WidthCm,
    decimal HeightCm,
    decimal? WeightKg)
{
    /// <summary>
    /// Gets a value indicating whether every dimension is present and positive. An omitted
    /// measurement arrives as zero, which means "unknown", not "zero-sized".
    /// </summary>
    public bool IsUsable
    {
        get { return LengthCm > 0m && WidthCm > 0m && HeightCm > 0m; }
    }
}
