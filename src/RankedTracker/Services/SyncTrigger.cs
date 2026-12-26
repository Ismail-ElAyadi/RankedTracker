namespace RankedTracker.Services;

/// <summary>Permet aux commandes de réveiller la synchronisation sans attendre l'intervalle.</summary>
public sealed class SyncTrigger
{
    private readonly SemaphoreSlim _signal = new(0, 1);
    private readonly Lock _gate = new();

    public void Request()
    {
        lock (_gate)
        {
            if (_signal.CurrentCount == 0)
                _signal.Release();
        }
    }

    /// <summary>Rend la main au premier des deux : demande explicite ou délai écoulé.</summary>
    public async Task WaitAsync(TimeSpan delay, TimeProvider time, CancellationToken ct)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var signal = _signal.WaitAsync(linked.Token);
        var timer = Task.Delay(delay, time, linked.Token);
        await Task.WhenAny(signal, timer);
        await linked.CancelAsync();
        await ((Task)signal).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        ct.ThrowIfCancellationRequested();
    }
}
