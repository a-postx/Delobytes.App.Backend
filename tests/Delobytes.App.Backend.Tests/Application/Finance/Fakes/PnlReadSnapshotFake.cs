using Delobytes.App.Backend.Finance.Application.Interfaces;

namespace Delobytes.App.Backend.Tests.Application.Finance.Fakes;

internal sealed class PnlReadSnapshotFake : IPnlReadSnapshot
{
    public int Begins { get; private set; }

    public Task<IAsyncDisposable> BeginAsync(CancellationToken cancellationToken)
    {
        Begins++;
        return Task.FromResult<IAsyncDisposable>(new Scope());
    }

    private sealed class Scope : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            return ValueTask.CompletedTask;
        }
    }
}
