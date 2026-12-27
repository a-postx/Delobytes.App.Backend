using System.Diagnostics;
using Delobytes.App.Backend.Contracts.Observability;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Application.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Delobytes.App.Backend.Identity.Infrastructure.BackgroundServices;

/// <summary>
/// Deletes expired or long-revoked sessions and stale refresh tokens. The first sweep runs after
/// <see cref="SessionOptions.CleanupStartupDelay"/> to avoid competing with application startup.
/// </summary>
public class SessionCleanupHostedService : BackgroundService
{
    private const int DefaultRetentionDays = 30;
    private const int DefaultStartupDelayMinutes = 15;
    private const int DefaultIntervalHours = 24;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly SessionOptions _options;
    private readonly ILogger<SessionCleanupHostedService> _logger;
    private readonly TimeProvider _timeProvider;

    /// <param name="scopeFactory">Factory for the scope owning the DbContext.</param>
    /// <param name="options">Retention, startup delay and interval settings.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="timeProvider">Clock used for delays, timers and the retention cutoff.</param>
    public SessionCleanupHostedService(
        IServiceScopeFactory scopeFactory,
        IOptions<SessionOptions> options,
        ILogger<SessionCleanupHostedService> logger,
        TimeProvider timeProvider)
    {
        _scopeFactory = scopeFactory;
        _options = options.Value;
        _logger = logger;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            TimeSpan startupDelay = GetStartupDelay();

            if (startupDelay > TimeSpan.Zero)
            {
                await Task.Delay(startupDelay, _timeProvider, stoppingToken);
            }

            using PeriodicTimer timer = new PeriodicTimer(GetInterval(), _timeProvider);

            await RunSweepSafeAsync(stoppingToken);

            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await RunSweepSafeAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    /// <summary>
    /// Deletes stale refresh tokens and expired or long-revoked sessions.
    /// </summary>
    /// <param name="now">Current time.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of deleted sessions.</returns>
    public async Task<int> CleanupAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        long started = Stopwatch.GetTimestamp();
        DateTimeOffset threshold = now.AddDays(-GetRetentionDays());

        using IServiceScope scope = _scopeFactory.CreateScope();
        ISessionRepository repository = scope.ServiceProvider.GetRequiredService<ISessionRepository>();
        int deletedTokens = await repository.DeleteRefreshTokensBeforeAsync(threshold, cancellationToken);
        int deletedSessions = await repository.DeleteExpiredBeforeAsync(threshold, cancellationToken);

        DelobytesMetrics.RecordSessionCleanup(
            Stopwatch.GetElapsedTime(started),
            deletedSessions,
            deletedTokens);

        _logger.LogInformation(
            "SessionCleanupHostedService: deleted {DeletedSessions} expired or revoked session(s) and "
            + "{DeletedTokens} stale refresh token(s) before {Threshold:O}.",
            deletedSessions,
            deletedTokens,
            threshold);

        return deletedSessions;
    }

    private async Task RunSweepSafeAsync(CancellationToken stoppingToken)
    {
        try
        {
            await CleanupAsync(_timeProvider.GetUtcNow(), stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            DelobytesMetrics.RecordSessionCleanupFailed();
            _logger.LogError(exception, "SessionCleanupHostedService: sweep failed.");
        }
    }

    private TimeSpan GetStartupDelay()
    {
        if (_options.CleanupStartupDelayMinutes < 0)
        {
            _logger.LogWarning(
                "SessionCleanupHostedService: invalid startup delay {DelayMinutes}, falling back to {DefaultMinutes}.",
                _options.CleanupStartupDelayMinutes,
                DefaultStartupDelayMinutes);

            return TimeSpan.FromMinutes(DefaultStartupDelayMinutes);
        }

        return TimeSpan.FromMinutes(_options.CleanupStartupDelayMinutes);
    }

    private TimeSpan GetInterval()
    {
        if (_options.CleanupIntervalHours <= 0)
        {
            _logger.LogWarning(
                "SessionCleanupHostedService: invalid interval {IntervalHours}, falling back to {DefaultHours}.",
                _options.CleanupIntervalHours,
                DefaultIntervalHours);

            return TimeSpan.FromHours(DefaultIntervalHours);
        }

        return TimeSpan.FromHours(_options.CleanupIntervalHours);
    }

    private int GetRetentionDays()
    {
        if (_options.CleanupRetentionDays <= 0)
        {
            _logger.LogWarning(
                "SessionCleanupHostedService: invalid retention {RetentionDays}, falling back to {DefaultDays}.",
                _options.CleanupRetentionDays,
                DefaultRetentionDays);

            return DefaultRetentionDays;
        }

        return _options.CleanupRetentionDays;
    }
}
