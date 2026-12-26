using RankedTracker.Models;

namespace RankedTracker.Services;

public enum PerformanceBadge { None, Mvp, Ace }

public sealed record PerformanceResult(double Score, int Position, PerformanceBadge Badge)
{
    public int DisplayScore => (int)Math.Round(Score, MidpointRounding.AwayFromZero);
}

public static class PerformanceScorer
{
    private const double KdaReference = 6;
    private const double KillParticipationReference = 0.70;
    private const double DamageShareReference = 0.30;
    private const double CsPerMinuteReference = 9;
    private const double VisionPerMinuteReference = 1.0;
    private const double SupportVisionPerMinuteReference = 2.5;

    public static double Kda(MatchParticipant p) => (p.Kills + p.Assists) / (double)Math.Max(1, p.Deaths);

    public static double KillParticipation(MatchParticipant p, MatchDto match)
    {
        var teamKills = match.Info.Participants.Where(x => x.TeamId == p.TeamId).Sum(x => x.Kills);
        return teamKills == 0 ? 0 : (p.Kills + p.Assists) / (double)teamKills;
    }

    public static double CsPerMinute(MatchParticipant p, MatchDto match) => p.CreepScore / Minutes(match);

    public static double VisionPerMinute(MatchParticipant p, MatchDto match) => p.VisionScore / Minutes(match);

    public static bool IsSupport(MatchParticipant p) => string.Equals(p.TeamPosition, "UTILITY", StringComparison.OrdinalIgnoreCase);

    public static double Score(MatchParticipant p, MatchDto match)
    {
        var support = IsSupport(p);
        var team = match.Info.Participants.Where(x => x.TeamId == p.TeamId).ToList();
        var damage = Math.Max(
            Share(p.TotalDamageDealtToChampions, team.Sum(x => (long)x.TotalDamageDealtToChampions)),
            Share(p.TotalDamageTaken, team.Sum(x => (long)x.TotalDamageTaken)));

        return 30 * Part(Kda(p), KdaReference)
               + (support ? 25 : 20) * Part(KillParticipation(p, match), KillParticipationReference)
               + (support ? 10 : 20) * Part(damage, DamageShareReference)
               + (support ? 0 : 15) * Part(CsPerMinute(p, match), CsPerMinuteReference)
               + (support ? 25 : 5) * Part(VisionPerMinute(p, match),
                   support ? SupportVisionPerMinuteReference : VisionPerMinuteReference)
               + (p.Win ? 10 : 0);
    }

    /// <summary>Classement des joueurs de la partie, indexé par participant.</summary>
    public static IReadOnlyDictionary<MatchParticipant, PerformanceResult> Rank(MatchDto match)
    {
        var ordered = match.Info.Participants
            .Select(p => (Participant: p, Score: Score(p, match)))
            .OrderByDescending(x => x.Score)
            .ThenByDescending(x => x.Participant.TotalDamageDealtToChampions)
            .ThenBy(x => x.Participant.ParticipantId)
            .ToList();

        var mvp = ordered.FirstOrDefault(x => x.Participant.Win).Participant;
        var ace = ordered.FirstOrDefault(x => !x.Participant.Win).Participant;

        var results = new Dictionary<MatchParticipant, PerformanceResult>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < ordered.Count; i++)
        {
            var (participant, score) = ordered[i];
            var badge = ReferenceEquals(participant, mvp) ? PerformanceBadge.Mvp
                : ReferenceEquals(participant, ace) ? PerformanceBadge.Ace
                : PerformanceBadge.None;
            results[participant] = new PerformanceResult(score, i + 1, badge);
        }
        return results;
    }

    private static double Minutes(MatchDto match) => Math.Max(1, match.Duration.TotalSeconds) / 60;

    private static double Part(double value, double reference) => Math.Min(1, value / reference);

    private static double Share(int value, long total) => total <= 0 ? 0 : value / (double)total;
}
