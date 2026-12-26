using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Application.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Delobytes.App.Backend.Identity.Infrastructure.BackgroundServices;

/// <summary>
/// Ticks on a fixed interval and deletes OAuth authorization states and login tickets whose
/// expiry passed more than <see cref="OAuthLoginCleanupOptions.RetentionDays"/> ago. Expired rows
/// can no longer be redeemed; the sweep bounds the growth of both handshake tables.
/// </summary>
public class OAuthLoginCleanupHostedService : BackgroundService
{
    private const int DefaultRetentionDays = 14;
    private const int DefaultIntervalHours = 24;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly OAuthLoginCleanupOptions _options;
    private readonly ILogger<OAuthLoginCleanupHostedService> _logger;
    private readonly TimeProvider _timeProvider;

    /// <param name="scopeFactory">Factory for the scope that owns the DbContext.</param>
    /// <param name="options">Retention policy.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="timeProvider">Clock used to derive the retention cutoff.</param>
    public OAuthLoginCleanupHostedService(
        IServiceScopeFactory scopeFactory,
        IOptions<OAuthLoginCleanupOptions> options,
        ILogger<OAuthLoginCleanupHostedService> logger,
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
        using PeriodicTimer timer = new PeriodicTimer(GetInterval());

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await CleanupAsync(_timeProvider.GetUtcNow(), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "OAuthLoginCleanupHostedService: tick failed.");
            }
        }
    }

    /// <summary>
    /// Deletes states and tickets whose expiry is older than the retention period.
    /// </summary>
    /// <param name="now">Current time; the retention cutoff is derived from it.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Total number of deleted rows.</returns>
    public async Task<int> CleanupAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        DateTimeOffset threshold = now.AddDays(-GetRetentionDays());

        using IServiceScope scope = _scopeFactory.CreateScope();

        IOAuthLoginRepository loginRepository = scope.ServiceProvider.GetRequiredService<IOAuthLoginRepository>();

        int deletedCount = await loginRepository.DeleteExpiredBeforeAsync(threshold, cancellationToken);

        _logger.LogInformation(
            "OAuthLoginCleanupHostedService: deleted {DeletedCount} expired OAuth state(s)/ticket(s) with ExpiresAt before {Threshold:O}.",
            deletedCount,
            threshold);

        return deletedCount;
    }

    // PeriodicTimer rejects a non-positive period, and a misconfigured interval must not take
    // the whole host down at startup: fall back to the documented default instead.
    private TimeSpan GetInterval()
    {
        if (_options.IntervalHours <= 0)
        {
            _logger.LogWarning(
                "OAuthLoginCleanupHostedService: invalid interval {IntervalHours} hour(s), falling back to {DefaultIntervalHours}.",
                _options.IntervalHours,
                DefaultIntervalHours);

            return TimeSpan.FromHours(DefaultIntervalHours);
        }

        return TimeSpan.FromHours(_options.IntervalHours);
    }

    private int GetRetentionDays()
    {
        if (_options.RetentionDays <= 0)
        {
            _logger.LogWarning(
                "OAuthLoginCleanupHostedService: invalid retention {RetentionDays} day(s), falling back to {DefaultRetentionDays}.",
                _options.RetentionDays,
                DefaultRetentionDays);

            return DefaultRetentionDays;
        }

        return _options.RetentionDays;
    }
}
