namespace RankedTracker.Models;

/// <summary>Rang d'une file à un instant donné ; Tier null = non classé.</summary>
public sealed record RankSnapshot(string? Tier, string? Rank, int LeaguePoints, int Wins, int Losses)
{
    public static RankSnapshot Unranked { get; } = new(null, null, 0, 0, 0);

    public int Games => Wins + Losses;

    public static RankSnapshot From(LeagueEntry? entry) => entry is null
        ? Unranked
        : new(entry.Tier, entry.Rank, entry.LeaguePoints, entry.Wins, entry.Losses);

    public static RankSnapshot For(IEnumerable<LeagueEntry> entries, int queueId) =>
        From(entries.FirstOrDefault(e => e.QueueType == Queues.LeagueType(queueId)));
}

/// <summary>Ce que la card affiche dans la case du rang.</summary>
/// <param name="Current">null : rang inconnu pour cette partie (rattrapage).</param>
/// <param name="Delta">Variation de LP, null si elle n'est pas calculable.</param>
/// <param name="Games">Nombre de parties couvertes par la variation.</param>
/// <param name="Estimated">Vrai si la variation est une répartition estimée, pas une mesure.</param>
/// <param name="Change">Changement de palier ou de division.</param>
public sealed record CardRank(RankSnapshot? Current, int? Delta = null, int Games = 1,
    bool Estimated = false, RankChange Change = RankChange.None)
{
    public static CardRank CatchUp { get; } = new((RankSnapshot?)null);
}

public enum RankChange { None, Promotion, Demotion }

public static class RankMath
{
    private static readonly string[] Divisioned = ["IRON", "BRONZE", "SILVER", "GOLD", "PLATINUM", "EMERALD", "DIAMOND"];
    private static readonly string[] Divisions = ["IV", "III", "II", "I"];
    private static readonly string[] Apex = ["MASTER", "GRANDMASTER", "CHALLENGER"];

    public static bool IsApex(string? tier) => tier?.ToUpperInvariant() is "MASTER" or "GRANDMASTER" or "CHALLENGER";

    /// <summary>LP cumulés depuis Iron IV, pour comparer deux rangs même après une promotion.</summary>
    public static int? ToAbsoluteLp(RankSnapshot snapshot)
    {
        if (snapshot.Tier is null)
            return null;
        if (IsApex(snapshot.Tier))
            return Divisioned.Length * 400 + snapshot.LeaguePoints;

        var tier = Array.IndexOf(Divisioned, snapshot.Tier.ToUpperInvariant());
        var division = Array.IndexOf(Divisions, snapshot.Rank?.ToUpperInvariant());
        return tier < 0 || division < 0 ? null : tier * 400 + division * 100 + snapshot.LeaguePoints;
    }

    /// <summary>Promotion ou relégation entre deux rangs classés.</summary>
    public static RankChange Change(RankSnapshot before, RankSnapshot after)
    {
        var (from, to) = (Step(before), Step(after));
        if (from is null || to is null || from == to)
            return RankChange.None;
        return to > from ? RankChange.Promotion : RankChange.Demotion;
    }

    private static int? Step(RankSnapshot snapshot)
    {
        var tier = snapshot.Tier?.ToUpperInvariant();
        if (tier is null)
            return null;
        // Les paliers Master+ n'ont pas de division mais restent ordonnés entre eux.
        var apex = Array.IndexOf(Apex, tier);
        if (apex >= 0)
            return (Divisioned.Length + apex) * 4;
        var index = Array.IndexOf(Divisioned, tier);
        var division = Array.IndexOf(Divisions, snapshot.Rank?.ToUpperInvariant());
        return index < 0 || division < 0 ? null : index * 4 + division;
    }

    /// <summary>Delta entre le rang enregistré et le rang actuel ; null s'il n'y a rien de fiable à annoncer.</summary>
    public static int? Delta(RankSnapshot before, RankSnapshot after)
    {
        if (after.Games - before.Games <= 0)
            return null;
        return ToAbsoluteLp(after) - ToAbsoluteLp(before);
    }
}
