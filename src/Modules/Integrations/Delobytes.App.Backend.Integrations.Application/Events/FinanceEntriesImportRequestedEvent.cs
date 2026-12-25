namespace Delobytes.App.Backend.Integrations.Application.Events;

/// <summary>
/// Published by the worker when a finance import run is dispatched.
/// </summary>
public record FinanceEntriesImportRequestedEvent
{
    public Guid JobRunId { get; init; }

    public Guid ConnectionId { get; init; }
}
