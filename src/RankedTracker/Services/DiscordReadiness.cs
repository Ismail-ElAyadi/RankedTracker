namespace RankedTracker.Services;

/// <summary>Signale que Discord a envoyé son premier « Ready ».</summary>
public sealed class DiscordReadiness
{
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task Ready => _ready.Task;

    public void SetReady() => _ready.TrySetResult();
}
