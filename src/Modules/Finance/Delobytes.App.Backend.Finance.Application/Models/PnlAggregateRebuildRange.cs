namespace Delobytes.App.Backend.Finance.Application.Models;

/// <summary>
/// Date range of one tenant whose daily P&amp;L aggregates have never been built.
/// </summary>
public sealed class PnlAggregateRebuildRange
{
    public Guid TenantId { get; set; }

    public DateOnly From { get; set; }

    public DateOnly To { get; set; }
}
