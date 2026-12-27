namespace Delobytes.App.Backend.Billing.Domain.Entities;

/// <summary>
/// Named counter used to generate human-readable invoice numbers.
/// </summary>
public class BillingSequence
{
    public string Name { get; set; } = default!;

    public long Value { get; set; }
}
