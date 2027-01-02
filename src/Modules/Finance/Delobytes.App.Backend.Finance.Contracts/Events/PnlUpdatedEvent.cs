namespace Delobytes.App.Backend.Finance.Contracts.Events;

/// <summary>
/// Published after a pass of P&amp;L recomputation changed lines. The consumer rebuilds the
/// aggregate rows of the affected date range; the tenant travels in the message headers.
/// </summary>
public sealed record PnlUpdatedEvent
{
    public DateOnly From { get; init; }

    public DateOnly To { get; init; }

    public DateTimeOffset OccurredAt { get; init; }
}
