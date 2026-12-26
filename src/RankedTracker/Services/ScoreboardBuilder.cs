using System.Text;
using Discord;
using RankedTracker.Models;

namespace RankedTracker.Services;

public static class ScoreboardBuilder
{
    private const int ChampionWidth = 12;
    private const int PlayerWidth = 12;

    public static Embed Build(MatchDto match, IDataDragonService dataDragon)
    {
        var description = new StringBuilder();
        foreach (var team in match.Info.Participants.GroupBy(p => p.TeamId).OrderBy(g => g.Key))
        {
            var icon = team.Key == 100 ? "🟦" : "🟥";
            var name = team.Key == 100 ? "Blue Team" : "Red Team";
            var result = match.IsRemake ? "REMAKE" : team.First().Win ? "VICTORY" : "DEFEAT";

            description.Append($"{icon} **{name}** — {result} — {team.Sum(p => p.Kills)} kills\n```\n");
            description.Append(Row("Champion", "Joueur", "KDA", "DMG", "CS"));
            foreach (var p in team)
            {
                description.Append(Row(
                    dataDragon.ChampionName(p.ChampionId, p.ChampionName),
                    PlayerName(p),
                    $"{p.Kills}/{p.Deaths}/{p.Assists}",
                    TextUtils.Thousands(p.TotalDamageDealtToChampions),
                    p.CreepScore.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            }
            description.Append("```\n");
        }

        return new EmbedBuilder()
            .WithTitle($"Scoreboard • {TextUtils.Duration(match.Duration)} • {Queues.Label(match.Info.QueueId)}")
            .WithDescription(TextUtils.Truncate(description.ToString(), EmbedBuilder.MaxDescriptionLength))
            .WithColor(new Color(MatchCardFactory.VictoryColor))
            .WithTimestamp(new DateTimeOffset(match.EndedAtUtc, TimeSpan.Zero))
            .Build();
    }

    public static ScoreboardModel Model(MatchDto match, IDataDragonService dataDragon)
    {
        var performances = PerformanceScorer.Rank(match);
        var maxDamage = match.Info.Participants.Max(p => p.TotalDamageDealtToChampions);

        var teams = match.Info.Participants.GroupBy(p => p.TeamId).OrderBy(g => g.Key).Select(team => new ScoreboardTeam(
            team.Key == 100,
            match.IsRemake ? BannerOutcome.Remake : team.First().Win ? BannerOutcome.Victory : BannerOutcome.Defeat,
            team.Sum(p => p.Kills),
            TextUtils.Thousands(team.Sum(p => p.GoldEarned)),
            team.Select(p => new ScoreboardRow
            {
                ChampionName = dataDragon.ChampionName(p.ChampionId, p.ChampionName),
                PortraitUrl = dataDragon.ChampionIconUrl(p.ChampionId),
                Level = p.ChampLevel,
                SpellUrls = [dataDragon.SpellIconUrl(p.Summoner1Id), dataDragon.SpellIconUrl(p.Summoner2Id)],
                Player = PlayerName(p),
                Kda = $"{p.Kills} / {p.Deaths} / {p.Assists}",
                Damage = TextUtils.Thousands(p.TotalDamageDealtToChampions),
                DamageShare = maxDamage <= 0 ? 0 : p.TotalDamageDealtToChampions / (double)maxDamage,
                Cs = p.CreepScore.ToString(System.Globalization.CultureInfo.InvariantCulture),
                Items = new[] { p.Item0, p.Item1, p.Item2, p.Item3, p.Item4, p.Item5, p.Item6 }
                    .Select(id => MatchCardFactory.Slot(id, dataDragon)).ToList(),
                Badge = match.IsRemake ? null : MatchCardFactory.BadgeFor(performances[p])
            }).ToList())).ToList();

        return new ScoreboardModel(Queues.Label(match.Info.QueueId), MatchCardFactory.Clock(match.Duration), teams);
    }

    private static string PlayerName(MatchParticipant p) =>
        !string.IsNullOrWhiteSpace(p.RiotIdGameName) ? p.RiotIdGameName
        : !string.IsNullOrWhiteSpace(p.SummonerName) ? p.SummonerName
        : "?";

    private static string Row(string champion, string player, string kda, string damage, string cs) =>
        $"{Cell(champion, ChampionWidth)} {Cell(player, PlayerWidth)} {Cell(kda, 8)} {damage,6} {cs,3}\n";

    // Un accent grave dans un nom fermerait le bloc de code.
    private static string Cell(string text, int width) =>
        TextUtils.Truncate(text.Replace('`', '\'').Replace('\n', ' '), width).PadRight(width);
}
