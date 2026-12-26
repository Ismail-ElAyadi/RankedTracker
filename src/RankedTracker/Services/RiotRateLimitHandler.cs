using System.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RankedTracker.Configuration;

namespace RankedTracker.Services;

/// <summary>Quota proactif, 429/Retry-After, puis backoff sur les 5xx et les erreurs réseau.</summary>
public sealed class RiotRateLimitHandler(
    RiotRateLimiter limiter,
    IOptions<RiotOptions> options,
    TimeProvider time,
    ILogger<RiotRateLimitHandler> logger) : DelegatingHandler
{
    private static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan DefaultRetryAfter = TimeSpan.FromSeconds(5);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var host = request.RequestUri!.Host;
        var maxRetries = options.Value.MaxRetries;

        for (var attempt = 0; ; attempt++)
        {
            await limiter.WaitForSlotAsync(host, cancellationToken);

            HttpResponseMessage response;
            using (var timeout = new CancellationTokenSource(AttemptTimeout, time))
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token))
            {
                try
                {
                    response = await base.SendAsync(Clone(request), linked.Token);
                    await response.Content.LoadIntoBufferAsync(linked.Token);
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException
                                           && !cancellationToken.IsCancellationRequested)
                {
                    if (attempt >= maxRetries)
                        throw new HttpRequestException("L'API Riot ne répond pas.", ex);
                    logger.LogWarning("Erreur réseau vers {Host}, nouvel essai ({Attempt}/{Max}).", host, attempt + 1, maxRetries);
                    await Task.Delay(Backoff(attempt), time, cancellationToken);
                    continue;
                }
            }

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var wait = RetryAfter(response);
                limiter.Block(host, wait);
                if (attempt >= maxRetries)
                    return response;
                logger.LogWarning("Quota Riot atteint sur {Host}, pause de {Seconds:F0} s.", host, wait.TotalSeconds);
            }
            else if ((int)response.StatusCode >= 500)
            {
                if (attempt >= maxRetries)
                    return response;
                logger.LogWarning("Riot a répondu {Status} sur {Host}, nouvel essai.", (int)response.StatusCode, host);
                response.Dispose();
                await Task.Delay(Backoff(attempt), time, cancellationToken);
                continue;
            }
            else
            {
                return response;
            }

            response.Dispose();
        }
    }

    private TimeSpan RetryAfter(HttpResponseMessage response)
    {
        var header = response.Headers.RetryAfter;
        var wait = header?.Delta ?? (header?.Date - time.GetUtcNow()) ?? DefaultRetryAfter;
        return wait > TimeSpan.Zero ? wait : TimeSpan.FromSeconds(1);
    }

    private static TimeSpan Backoff(int attempt) => TimeSpan.FromSeconds(Math.Min(30, Math.Pow(2, attempt)));

    // Une requête déjà envoyée ne peut pas l'être deux fois.
    private static HttpRequestMessage Clone(HttpRequestMessage request)
    {
        var clone = new HttpRequestMessage(request.Method, request.RequestUri) { Version = request.Version };
        foreach (var header in request.Headers)
            clone.Headers.TryAddWithoutValidation(header.Key, header.Value);
        return clone;
    }
}
