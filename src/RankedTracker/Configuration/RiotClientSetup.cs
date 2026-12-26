using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RankedTracker.Services;

namespace RankedTracker.Configuration;

public static class RiotClientSetup
{
    /// <summary>Client Riot complet : cache des parties, quota, clé en en-tête.</summary>
    public static IHttpClientBuilder AddRiotClient(this IServiceCollection services)
    {
        services.AddMemoryCache(cache => cache.SizeLimit = 200);
        services.AddSingleton<RiotRateLimiter>();
        services.AddTransient<RiotRateLimitHandler>();
        return services.AddHttpClient<IRiotApiClient, RiotApiClient>((provider, http) =>
            {
                http.DefaultRequestHeaders.Add("X-Riot-Token",
                    provider.GetRequiredService<IOptions<RiotOptions>>().Value.ApiKey.Trim());
                // Le délai est géré par tentative : un délai global couperait les attentes de quota.
                http.Timeout = Timeout.InfiniteTimeSpan;
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
            .SetHandlerLifetime(Timeout.InfiniteTimeSpan)
            .AddHttpMessageHandler<RiotRateLimitHandler>();
    }
}
