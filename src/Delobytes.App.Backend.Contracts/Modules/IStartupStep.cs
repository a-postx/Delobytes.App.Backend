namespace Delobytes.App.Backend.Contracts.Modules;

/// <summary>
/// One-shot host startup work contributed by a module. Steps run after migrations and before the
/// host starts serving, in module registration order. Must be idempotent: the host may restart
/// after a step completed.
/// </summary>
public interface IStartupStep
{
    /// <summary>
    /// Short human-readable step name used in logs.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Runs the step.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public Task RunAsync(CancellationToken cancellationToken = default);
}
