using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using RankedTracker.Models;

namespace RankedTracker.Services;

public sealed class RiotApiClient(HttpClient http, IMemoryCache cache) : IRiotApiClient
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task<RiotAccount?> GetAccountByRiotIdAsync(RiotRegion region, string gameName, string tagLine, CancellationToken ct = default) =>
        GetAsync<RiotAccount>(region.AccountRoute(),
            $"/riot/account/v1/accounts/by-riot-id/{Uri.EscapeDataString(gameName)}/{Uri.EscapeDataString(tagLine)}", ct);

    public Task<RiotSummoner?> GetSummonerByPuuidAsync(RiotRegion region, string puuid, CancellationToken ct = default) =>
        GetAsync<RiotSummoner>(region.Platform(), $"/lol/summoner/v4/summoners/by-puuid/{Uri.EscapeDataString(puuid)}", ct);

    public async Task<IReadOnlyList<LeagueEntry>> GetLeagueEntriesByPuuidAsync(RiotRegion region, string puuid, CancellationToken ct = default) =>
        await GetAsync<List<LeagueEntry>>(region.Platform(), $"/lol/league/v4/entries/by-puuid/{Uri.EscapeDataString(puuid)}", ct) ?? [];

    public async Task<IReadOnlyList<string>> GetMatchIdsAsync(RiotRegion region, string puuid, int start, int count, long? startTime,
        CancellationToken ct = default)
    {
        var path = $"/lol/match/v5/matches/by-puuid/{Uri.EscapeDataString(puuid)}/ids?type=ranked&start={start}&count={count}";
        if (startTime is { } time)
            path += $"&startTime={time}";
        return await GetAsync<List<string>>(region.MatchRoute(), path, ct) ?? [];
    }

    public async Task<MatchDto?> GetMatchAsync(RiotRegion region, string matchId, CancellationToken ct = default)
    {
        var key = "match:" + matchId;
        if (cache.TryGetValue(key, out MatchDto? cached))
            return cached;

        var match = await GetAsync<MatchDto>(region.MatchRoute(), $"/lol/match/v5/matches/{Uri.EscapeDataString(matchId)}", ct);
        if (match is not null)
            cache.Set(key, match, new MemoryCacheEntryOptions { Size = 1 });
        return match;
    }

    private async Task<T?> GetAsync<T>(string route, string path, CancellationToken ct) where T : class
    {
        try
        {
            using var response = await http.GetAsync($"https://{route}.api.riotgames.com{path}", ct);
            if (response.StatusCode == HttpStatusCode.NotFound)
                return null;
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                throw new RiotAuthException();
            if (response.StatusCode == HttpStatusCode.BadRequest
                && (await response.Content.ReadAsStringAsync(ct)).Contains("decrypt", StringComparison.OrdinalIgnoreCase))
                throw new RiotBadPuuidException();
            if (!response.IsSuccessStatusCode)
                throw new RiotApiException($"L'API Riot a répondu {(int)response.StatusCode} ({response.ReasonPhrase}).");

            return await response.Content.ReadFromJsonAsync<T>(Json, ct);
        }
        catch (HttpRequestException ex)
        {
            throw new RiotApiException("L'API Riot est injoignable.", ex);
        }
        catch (JsonException ex)
        {
            throw new RiotApiException("Réponse illisible de l'API Riot.", ex);
        }
    }
}
