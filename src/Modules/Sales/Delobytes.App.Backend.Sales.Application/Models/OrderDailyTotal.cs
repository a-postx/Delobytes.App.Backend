namespace Delobytes.App.Backend.Sales.Application.Models;

/// <summary>
/// One tenant-local calendar day of aggregated order statistics. Produced by the repository in
/// SQL and rolled up into the chart's day/week/month buckets.
/// </summary>
public class OrderDailyTotal
{
    /// <summary>Gets or sets the tenant-local calendar day.</summary>
    public DateOnly Day { get; set; }

    /// <summary>Gets or sets the ordered units on this day.</summary>
    public int Quantity { get; set; }

    /// <summary>Gets or sets the ordered amount on this day.</summary>
    public decimal Amount { get; set; }

    /// <summary>Gets or sets the number of distinct orders that placed a line on this day.</summary>
    public int OrderCount { get; set; }
}
