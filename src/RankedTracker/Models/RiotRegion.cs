using System.Globalization;

namespace RankedTracker.Models;

public enum RiotRegion
{
    EUW, EUNE, TR, RU, ME, NA, BR, LAN, LAS, KR, JP, OCE, SG, TW, VN
}

public static class RiotRegions
{
    /// <summary>Hôte de plateforme (Summoner-V4, League-V4) et préfixe des matchId.</summary>
    public static string Platform(this RiotRegion region) => region switch
    {
        RiotRegion.EUW => "euw1",
        RiotRegion.EUNE => "eun1",
        RiotRegion.TR => "tr1",
        RiotRegion.RU => "ru",
        RiotRegion.ME => "me1",
        RiotRegion.NA => "na1",
        RiotRegion.BR => "br1",
        RiotRegion.LAN => "la1",
        RiotRegion.LAS => "la2",
        RiotRegion.KR => "kr",
        RiotRegion.JP => "jp1",
        RiotRegion.OCE => "oc1",
        RiotRegion.SG => "sg2",
        RiotRegion.TW => "tw2",
        RiotRegion.VN => "vn2",
        _ => throw new ArgumentOutOfRangeException(nameof(region), region, null)
    };

    /// <summary>Routage régional de Match-V5.</summary>
    public static string MatchRoute(this RiotRegion region) => region switch
    {
        RiotRegion.EUW or RiotRegion.EUNE or RiotRegion.TR or RiotRegion.RU or RiotRegion.ME => "europe",
        RiotRegion.NA or RiotRegion.BR or RiotRegion.LAN or RiotRegion.LAS => "americas",
        RiotRegion.KR or RiotRegion.JP => "asia",
        RiotRegion.OCE or RiotRegion.SG or RiotRegion.TW or RiotRegion.VN => "sea",
        _ => throw new ArgumentOutOfRangeException(nameof(region), region, null)
    };

    /// <summary>Account-V1 n'existe pas sur « sea » : on passe par « asia ».</summary>
    public static string AccountRoute(this RiotRegion region)
    {
        var route = region.MatchRoute();
        return route == "sea" ? "asia" : route;
    }

    public static bool TryFromMatchId(string? matchId, out RiotRegion region)
    {
        region = default;
        var separator = matchId?.IndexOf('_') ?? -1;
        if (separator <= 0)
            return false;

        var prefix = matchId![..separator];
        foreach (var candidate in Enum.GetValues<RiotRegion>())
        {
            if (string.Equals(candidate.Platform(), prefix, StringComparison.OrdinalIgnoreCase))
            {
                region = candidate;
                return true;
            }
        }
        return false;
    }

    /// <summary>Découpe « EUW1_123 » en préfixe et numéro de partie.</summary>
    public static bool TrySplitMatchId(string? matchId, out string prefix, out long gameId)
    {
        prefix = "";
        gameId = 0;
        var separator = matchId?.IndexOf('_') ?? -1;
        if (separator <= 0)
            return false;
        prefix = matchId![..separator];
        return long.TryParse(matchId.AsSpan(separator + 1), NumberStyles.None, CultureInfo.InvariantCulture, out gameId);
    }
}
