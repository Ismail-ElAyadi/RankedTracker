using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using RankedTracker.Configuration;

namespace RankedTracker.Services;

/// <summary>Fenêtres glissantes par hôte. Singleton : la factory HTTP recrée les handlers, pas cet état.</summary>
public sealed class RiotRateLimiter(IOptions<RiotOptions> options, TimeProvider time)
{
    private static readonly TimeSpan ShortWindow = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan LongWindow = TimeSpan.FromSeconds(120);

    private readonly ConcurrentDictionary<string, HostState> _hosts = new(StringComparer.OrdinalIgnoreCase);

    public async Task WaitForSlotAsync(string host, CancellationToken ct)
    {
        var state = _hosts.GetOrAdd(host, _ => new HostState());
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            TimeSpan wait;
            lock (state)
            {
                var now = time.GetUtcNow();
                Prune(state.Short, now - ShortWindow);
                Prune(state.Long, now - LongWindow);

                wait = state.BlockedUntil - now;
                if (state.Short.Count >= options.Value.RequestsPerSecond)
                    wait = Max(wait, state.Short.Peek() + ShortWindow - now);
                if (state.Long.Count >= options.Value.RequestsPerTwoMinutes)
                    wait = Max(wait, state.Long.Peek() + LongWindow - now);

                if (wait <= TimeSpan.Zero)
                {
                    state.Short.Enqueue(now);
                    state.Long.Enqueue(now);
                    return;
                }
            }
            await Task.Delay(wait, time, ct);
        }
    }

    /// <summary>Après un 429, plus aucune requête vers cet hôte avant l'échéance.</summary>
    public void Block(string host, TimeSpan duration)
    {
        var state = _hosts.GetOrAdd(host, _ => new HostState());
        lock (state)
        {
            var until = time.GetUtcNow() + duration;
            if (until > state.BlockedUntil)
                state.BlockedUntil = until;
        }
    }

    private static void Prune(Queue<DateTimeOffset> queue, DateTimeOffset limit)
    {
        while (queue.Count > 0 && queue.Peek() <= limit)
            queue.Dequeue();
    }

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;

    private sealed class HostState
    {
        public Queue<DateTimeOffset> Short { get; } = new();
        public Queue<DateTimeOffset> Long { get; } = new();
        public DateTimeOffset BlockedUntil { get; set; }
    }
}
