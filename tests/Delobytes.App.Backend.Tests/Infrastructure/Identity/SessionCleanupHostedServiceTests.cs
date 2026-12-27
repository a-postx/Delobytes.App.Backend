using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Application.Options;
using Delobytes.App.Backend.Identity.Infrastructure.BackgroundServices;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace Delobytes.App.Backend.Tests.Infrastructure.Identity;

/// <summary>
/// Tests the cleanup schedule: the first sweep waits for the configured startup delay, subsequent
/// sweeps follow the interval, and a failed sweep does not stop the service.
/// </summary>
public class SessionCleanupHostedServiceTests
{
    private static readonly DateTimeOffset StartTime = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ExecuteAsync_WaitsStartupDelayBeforeFirstSweepAndThenRepeatsOnInterval()
    {
        // Arrange
        SessionOptions options = new SessionOptions
        {
            CleanupStartupDelayMinutes = 15,
            CleanupIntervalHours = 24,
            CleanupRetentionDays = 30,
        };

        ManualTimeProvider timeProvider = new ManualTimeProvider(StartTime);
        Mock<ISessionRepository> repository = new Mock<ISessionRepository>();
        SemaphoreSlim sweeps = new SemaphoreSlim(0);

        repository
            .Setup(r => r.DeleteRefreshTokensBeforeAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(0);
        repository
            .Setup(r => r.DeleteExpiredBeforeAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Callback<DateTimeOffset, CancellationToken>((_, _) => sweeps.Release())
            .ReturnsAsync(0);

        using ServiceProvider provider = BuildProvider(repository.Object);
        using CancellationTokenSource cts = new CancellationTokenSource();
        SessionCleanupHostedService service = new SessionCleanupHostedService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            Microsoft.Extensions.Options.Options.Create(options),
            NullLogger<SessionCleanupHostedService>.Instance,
            timeProvider);

        // Act + Assert: no sweep before the startup delay.
        await service.StartAsync(cts.Token);
        await timeProvider.WaitForScheduledTimerAsync(cts.Token);

        timeProvider.Advance(TimeSpan.FromMinutes(14));
        (await sweeps.WaitAsync(TimeSpan.FromMilliseconds(100))).Should().BeFalse();

        // First sweep at +15 minutes.
        timeProvider.Advance(TimeSpan.FromMinutes(1));
        (await sweeps.WaitAsync(TimeSpan.FromSeconds(5))).Should().BeTrue();

        DateTimeOffset expectedThreshold = StartTime.AddMinutes(15).AddDays(-30);
        repository.Verify(
            r => r.DeleteRefreshTokensBeforeAsync(expectedThreshold, It.IsAny<CancellationToken>()),
            Times.Once);
        repository.Verify(
            r => r.DeleteExpiredBeforeAsync(expectedThreshold, It.IsAny<CancellationToken>()),
            Times.Once);

        // Second sweep after the configured interval.
        timeProvider.Advance(TimeSpan.FromHours(24));
        (await sweeps.WaitAsync(TimeSpan.FromSeconds(5))).Should().BeTrue();
        repository.Verify(
            r => r.DeleteExpiredBeforeAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()),
            Times.Exactly(2));
        repository.Verify(
            r => r.DeleteRefreshTokensBeforeAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()),
            Times.Exactly(2));

        await service.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task ExecuteAsync_WhenFirstSweepFails_ContinuesWithNextInterval()
    {
        // Arrange
        SessionOptions options = new SessionOptions
        {
            CleanupStartupDelayMinutes = 0,
            CleanupIntervalHours = 1,
        };

        ManualTimeProvider timeProvider = new ManualTimeProvider(StartTime);
        Mock<ISessionRepository> repository = new Mock<ISessionRepository>();
        SemaphoreSlim sweeps = new SemaphoreSlim(0);
        int callCount = 0;

        repository
            .Setup(r => r.DeleteRefreshTokensBeforeAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(0);
        repository
            .Setup(r => r.DeleteExpiredBeforeAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Returns<DateTimeOffset, CancellationToken>((_, _) =>
            {
                int call = Interlocked.Increment(ref callCount);
                sweeps.Release();

                if (call == 1)
                {
                    return Task.FromException<int>(new InvalidOperationException("Simulated sweep failure."));
                }

                return Task.FromResult(0);
            });

        using ServiceProvider provider = BuildProvider(repository.Object);
        using CancellationTokenSource cts = new CancellationTokenSource();
        SessionCleanupHostedService service = new SessionCleanupHostedService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            Microsoft.Extensions.Options.Options.Create(options),
            NullLogger<SessionCleanupHostedService>.Instance,
            timeProvider);

        // Act
        await service.StartAsync(cts.Token);
        (await sweeps.WaitAsync(TimeSpan.FromSeconds(5))).Should().BeTrue();

        timeProvider.Advance(TimeSpan.FromHours(1));
        (await sweeps.WaitAsync(TimeSpan.FromSeconds(5))).Should().BeTrue();

        // Assert
        callCount.Should().Be(2);
        await service.StopAsync(CancellationToken.None);
    }

    private static ServiceProvider BuildProvider(ISessionRepository repository)
    {
        ServiceCollection services = new ServiceCollection();
        services.AddScoped(_ => repository);
        return services.BuildServiceProvider();
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private readonly object _sync = new object();
        private readonly List<ManualTimer> _timers = new List<ManualTimer>();
        private DateTimeOffset _utcNow;

        public ManualTimeProvider(DateTimeOffset utcNow)
        {
            _utcNow = utcNow;
        }

        public override DateTimeOffset GetUtcNow()
        {
            lock (_sync)
            {
                return _utcNow;
            }
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            ManualTimer timer = new ManualTimer(this, callback, state);

            lock (_sync)
            {
                timer.ScheduleLocked(_utcNow, dueTime, period);
                _timers.Add(timer);
            }

            return timer;
        }

        public void Advance(TimeSpan delta)
        {
            DateTimeOffset target;

            lock (_sync)
            {
                target = _utcNow.Add(delta);
            }

            while (true)
            {
                List<ManualTimer> dueTimers = new List<ManualTimer>();

                lock (_sync)
                {
                    DateTimeOffset? nextDue = null;

                    foreach (ManualTimer timer in _timers)
                    {
                        if (timer.NextDue.HasValue
                            && timer.NextDue.Value <= target
                            && (!nextDue.HasValue || timer.NextDue.Value < nextDue.Value))
                        {
                            nextDue = timer.NextDue.Value;
                        }
                    }

                    if (!nextDue.HasValue)
                    {
                        _utcNow = target;
                        return;
                    }

                    _utcNow = nextDue.Value;

                    foreach (ManualTimer timer in _timers.ToArray())
                    {
                        if (timer.NextDue.HasValue && timer.NextDue.Value <= _utcNow)
                        {
                            dueTimers.Add(timer);
                            timer.AdvanceLocked(_utcNow);
                        }
                    }
                }

                foreach (ManualTimer timer in dueTimers)
                {
                    timer.Fire();
                }
            }
        }

        public async Task WaitForScheduledTimerAsync(CancellationToken cancellationToken)
        {
            DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(5);

            while (DateTimeOffset.UtcNow < deadline)
            {
                lock (_sync)
                {
                    if (_timers.Any(timer => timer.NextDue.HasValue))
                    {
                        return;
                    }
                }

                await Task.Delay(10, cancellationToken);
            }

            throw new TimeoutException("No timer was scheduled by the hosted service.");
        }

        private void Remove(ManualTimer timer)
        {
            lock (_sync)
            {
                _timers.Remove(timer);
            }
        }

        private sealed class ManualTimer : ITimer
        {
            private readonly ManualTimeProvider _owner;
            private readonly TimerCallback _callback;
            private readonly object? _state;
            private bool _disposed;
            private TimeSpan _period;

            public ManualTimer(ManualTimeProvider owner, TimerCallback callback, object? state)
            {
                _owner = owner;
                _callback = callback;
                _state = state;
            }

            public DateTimeOffset? NextDue { get; private set; }

            public void ScheduleLocked(DateTimeOffset now, TimeSpan dueTime, TimeSpan period)
            {
                _period = period;

                if (_disposed || dueTime == Timeout.InfiniteTimeSpan)
                {
                    NextDue = null;
                }
                else
                {
                    NextDue = now.Add(dueTime);
                }
            }

            public void AdvanceLocked(DateTimeOffset now)
            {
                if (_period == Timeout.InfiniteTimeSpan || _period <= TimeSpan.Zero)
                {
                    NextDue = null;
                }
                else
                {
                    NextDue = now.Add(_period);
                }
            }

            public void Fire()
            {
                if (!_disposed)
                {
                    _callback(_state);
                }
            }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                lock (_owner._sync)
                {
                    if (_disposed)
                    {
                        return false;
                    }

                    ScheduleLocked(_owner._utcNow, dueTime, period);
                    return true;
                }
            }

            public void Dispose()
            {
                lock (_owner._sync)
                {
                    _disposed = true;
                    NextDue = null;
                }

                _owner.Remove(this);
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }
}
