using Hexta.PushCampaigns.Campaigns;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hexta.PushCampaigns.AspNetCore.Internal;

/// <summary>
/// Runs <see cref="IPushCampaignDispatcher.DispatchDueAsync"/> every <see cref="DispatcherOptions.IntervalSeconds"/>,
/// in its own scope each time, and archives old results once a day. A failed run is logged and the next run goes
/// ahead; several servers may run it at once (the store's leases keep each campaign to one of them).
/// </summary>
internal sealed partial class CampaignDispatcherService : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly CampaignOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger<CampaignDispatcherService> _logger;
    private DateTimeOffset _lastArchive = DateTimeOffset.MinValue;

    public CampaignDispatcherService(IServiceScopeFactory scopes, IOptions<CampaignOptions> options, TimeProvider time, ILogger<CampaignDispatcherService> logger)
    {
        _scopes = scopes;
        _options = options.Value;
        _time = time;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(_options.Dispatcher.IntervalSeconds), _time);
        do
        {
            await RunOnceAsync(stoppingToken).ConfigureAwait(false);
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    /// <summary>One run: send what is due, and archive once a day. Never throws except for cancellation.</summary>
    internal async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            var scope = _scopes.CreateAsyncScope();
            await using var scopeDisposal = scope.ConfigureAwait(false);
            var dispatcher = scope.ServiceProvider.GetRequiredService<IPushCampaignDispatcher>();
            var report = await dispatcher.DispatchDueAsync(cancellationToken).ConfigureAwait(false);
            if (report.Sent.Count > 0 || report.Deferred.Count > 0)
            {
                Log.Dispatched(_logger, report.Sent.Count, report.Deferred.Count);
            }

            var now = _time.GetUtcNow();
            if (now - _lastArchive >= TimeSpan.FromDays(1))
            {
                _lastArchive = now;
                var archived = await dispatcher.ArchiveOldResultsAsync(cancellationToken).ConfigureAwait(false);
                if (archived > 0)
                {
                    Log.Archived(_logger, archived);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // A background loop must survive one failed run; the error is logged.
        catch (Exception error)
#pragma warning restore CA1031
        {
            Log.RunFailed(_logger, error.GetType().Name, error);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(201, LogLevel.Information, "Campaign dispatcher: {Sent} campaigns finished, {Deferred} waiting for quiet hours to end")]
        public static partial void Dispatched(ILogger logger, int sent, int deferred);

        [LoggerMessage(202, LogLevel.Information, "Campaign dispatcher: per-recipient results of {Count} old campaigns archived")]
        public static partial void Archived(ILogger logger, int count);

        [LoggerMessage(203, LogLevel.Error, "Campaign dispatcher run failed ({ErrorType}); the next run will try again")]
        public static partial void RunFailed(ILogger logger, string errorType, Exception error);
    }
}
