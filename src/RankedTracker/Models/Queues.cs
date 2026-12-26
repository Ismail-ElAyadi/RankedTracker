namespace RankedTracker.Models;

public static class Queues
{
    public const int SoloDuo = 420;
    public const int Flex = 440;

    public static IReadOnlyList<int> Ranked { get; } = [SoloDuo, Flex];

    public static bool IsRanked(int queueId) => queueId is SoloDuo or Flex;

    public static string LeagueType(int queueId) => queueId == Flex ? "RANKED_FLEX_SR" : "RANKED_SOLO_5x5";

    public static string Label(int queueId) => queueId == Flex ? "Ranked Flex" : "Ranked Solo Duo";
}
