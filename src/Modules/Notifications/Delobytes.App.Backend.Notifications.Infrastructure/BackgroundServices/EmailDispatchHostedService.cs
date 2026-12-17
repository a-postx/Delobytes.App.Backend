using Delobytes.App.Backend.Notifications.Application.Options;
using Delobytes.App.Backend.Notifications.Application.Processors;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Delobytes.App.Backend.Notifications.Infrastructure.BackgroundServices;

/// <summary>
/// Periodic dispatcher pass over the email outbox. Outbox rows are user-scoped rather than
/// tenant-scoped, so a single host-level scope per tick covers every pending message.
/// </summary>
public sealed class EmailDispatchHostedService : BackgroundService
{
    private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(10);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TimeProvider _timeProvider;
    private readonly IOptions<NotificationsOptions> _options;
    private readonly ILogger<EmailDispatchHostedService> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="EmailDispatchHostedService"/> class.
    /// </summary>
    public EmailDispatchHostedService(
        IServiceScopeFactory scopeFactory,
        TimeProvider timeProvider,
        IOptions<NotificationsOptions> options,
        ILogger<EmailDispatchHostedService> logger)
    {
        _scopeFactory = scopeFactory;
        _timeProvider = timeProvider;
        _options = options;
        _logger = logger;
    }

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(StartupDelay, _timeProvider, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        TimeSpan interval = TimeSpan.FromSeconds(_options.Value.Dispatch.IntervalSeconds);

        using PeriodicTimer timer = new PeriodicTimer(interval, _timeProvider);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunPassAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Email dispatch pass failed.");
            }

            try
            {
                if (!await timer.WaitForNextTickAsync(stoppingToken))
                {
                    return;
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task RunPassAsync(CancellationToken cancellationToken)
    {
        using IServiceScope scope = _scopeFactory.CreateScope();

        EmailMessageProcessor processor = scope.ServiceProvider.GetRequiredService<EmailMessageProcessor>();

        int count = await processor.ProcessOnceAsync(cancellationToken);

        if (count > 0)
        {
            _logger.LogInformation(
                "Email dispatch pass attempted {Count} message(s).",
                count);
        }
    }
}
