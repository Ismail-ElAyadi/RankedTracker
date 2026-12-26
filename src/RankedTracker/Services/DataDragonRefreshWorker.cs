using Microsoft.Extensions.Hosting;

namespace RankedTracker.Services;

/// <summary>Le premier chargement a lieu au démarrage ; ici, seulement les rafraîchissements.</summary>
public sealed class DataDragonRefreshWorker(IDataDragonService dataDragon, TimeProvider time) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(12);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await Task.Delay(Interval, time, stoppingToken);
                await dataDragon.RefreshAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Arrêt normal.
        }
    }
}
