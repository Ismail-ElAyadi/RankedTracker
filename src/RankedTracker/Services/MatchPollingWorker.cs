using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RankedTracker.Configuration;

namespace RankedTracker.Services;

public sealed class MatchPollingWorker(
    MatchSyncService sync,
    SyncTrigger trigger,
    DiscordReadiness readiness,
    IOptions<TrackingOptions> options,
    TimeProvider time,
    ILogger<MatchPollingWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await readiness.Ready.WaitAsync(stoppingToken);
            var interval = TimeSpan.FromMinutes(options.Value.PollIntervalMinutes);

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await sync.SyncAllAsync(stoppingToken);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogError(ex, "La synchronisation a échoué, nouvel essai au prochain passage.");
                }
                await trigger.WaitAsync(interval, time, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Arrêt normal.
        }
    }
}
