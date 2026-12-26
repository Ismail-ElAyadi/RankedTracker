using RankedTracker.Models;

namespace RankedTracker.Services;

public interface IRiotApiClient
{
    Task<RiotAccount?> GetAccountByRiotIdAsync(RiotRegion region, string gameName, string tagLine, CancellationToken ct = default);

    Task<RiotSummoner?> GetSummonerByPuuidAsync(RiotRegion region, string puuid, CancellationToken ct = default);

    Task<IReadOnlyList<LeagueEntry>> GetLeagueEntriesByPuuidAsync(RiotRegion region, string puuid, CancellationToken ct = default);

    /// <summary>Identifiants des parties classées, de la plus récente à la plus ancienne.</summary>
    /// <param name="startTime">Secondes Unix.</param>
    Task<IReadOnlyList<string>> GetMatchIdsAsync(RiotRegion region, string puuid, int start, int count, long? startTime,
        CancellationToken ct = default);

    Task<MatchDto?> GetMatchAsync(RiotRegion region, string matchId, CancellationToken ct = default);
}
