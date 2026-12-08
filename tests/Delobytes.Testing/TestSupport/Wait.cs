using System;
using System.Threading;
using System.Threading.Tasks;

namespace Delobytes.Testing;

/// <summary>
/// Polls a condition until it holds or the timeout expires. Unlike the private copies it replaces,
/// it throws on timeout: a silently swallowed wait turns a missing signal into a confusing failure
/// much later in the test.
/// </summary>
public static class Wait
{
    public static async Task UntilAsync(
        Func<bool> condition,
        TimeSpan timeout,
        string? because = null,
        CancellationToken cancellationToken = default)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow.Add(timeout);

        while (DateTimeOffset.UtcNow < deadline)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(50, cancellationToken);
        }

        throw new TimeoutException(because ?? $"Condition was not met within {timeout}.");
    }
}
