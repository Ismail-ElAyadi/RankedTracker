using System.Globalization;
using RankedTracker.Models;

namespace RankedTracker.Services;

public sealed record CardRequest
{
    public required MatchDto Match { get; init; }
    public required MatchParticipant Player { get; init; }
    public required CardRank Rank { get; init; }
    public required RiotRegion Region { get; init; }
    public required string GameName { get; init; }
    public required string TagLine { get; init; }
    public ulong? DiscordUserId { get; init; }
    public required string MatchPageUrlTemplate { get; init; }
}

public static class MatchCardFactory
{
    public const uint VictoryColor = 0x5383E8;
    public const uint DefeatColor = 0xE84057;
    public const uint RemakeColor = 0x95A5A6;
    private const int BarSize = 5;

    public static MatchCard Create(CardRequest request, IDataDragonService dataDragon, EmojiMapper emojis)
    {
        var (match, player) = (request.Match, request.Player);
        var remake = match.IsRemake;
        var performance = PerformanceScorer.Rank(match)[player];

        var fields = new List<CardField>
        {
            new("KDA", KdaText(player)),
            new("Farm & KP", FarmText(match, player)),
            DamageField(match, player, remake),
            new("Rank", RankText(request.Rank, emojis, remake))
        };
        if (!remake)
            fields.Add(new CardField("Performance", PerformanceText(performance)));
        fields.Add(new CardField("Runes", RunesText(player, dataDragon, emojis)));
        fields.Add(new CardField("Items", ItemsText(player, dataDragon, emojis), Inline: false));

        var championIcon = dataDragon.ChampionIconUrl(player.ChampionId);
        return new MatchCard
        {
            MatchId = match.Metadata.MatchId,
            PlayerName = $"{request.GameName}#{request.TagLine}",
            AvatarUrl = championIcon,
            Title = $"{TextUtils.Duration(match.Duration)} • {Queues.Label(match.Info.QueueId)}",
            Color = remake ? RemakeColor : player.Win ? VictoryColor : DefeatColor,
            Description = Description(request, dataDragon, emojis, remake),
            ThumbnailUrl = championIcon,
            Timestamp = new DateTimeOffset(match.EndedAtUtc, TimeSpan.Zero),
            Fields = fields,
            Footer = FlavorTextProvider.Get(match, player, performance.Badge),
            MatchPageUrl = MatchPageUrl(request.MatchPageUrlTemplate, request.Region, match.Metadata.MatchId,
                request.GameName, request.TagLine)
        };
    }

    public static string? MatchPageUrl(string template, RiotRegion region, string matchId, string gameName, string tagLine)
    {
        if (!RiotRegions.TrySplitMatchId(matchId, out _, out var gameId))
            return null;

        // Un compte transféré garde des parties jouées sur son ancienne région.
        if (RiotRegions.TryFromMatchId(matchId, out var matchRegion))
            region = matchRegion;

        var url = template
            .Replace("{region}", region.ToString().ToLowerInvariant())
            .Replace("{gameId}", gameId.ToString(CultureInfo.InvariantCulture))
            .Replace("{gameName}", Uri.EscapeDataString(gameName))
            .Replace("{tagLine}", Uri.EscapeDataString(tagLine));

        // Discord rejette tout le message si l'URL d'un bouton est invalide.
        return url.Length <= 512 && Uri.TryCreate(url, UriKind.Absolute, out var uri)
               && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
            ? url
            : null;
    }

    private static string Description(CardRequest request, IDataDragonService dataDragon, EmojiMapper emojis, bool remake)
    {
        var (match, player) = (request.Match, request.Player);
        var result = remake ? "REMAKE" : player.Win ? "VICTORY" : "DEFEAT";
        var text = $"**{result}** as {Champion(player, dataDragon, emojis)}";

        var role = RoleName(player.TeamPosition);
        if (role is not null)
        {
            text += $" ({role})";
            var opponent = match.Info.Participants.FirstOrDefault(p =>
                p.TeamId != player.TeamId && string.Equals(p.TeamPosition, player.TeamPosition, StringComparison.OrdinalIgnoreCase));
            if (opponent is not null)
                text += $" vs {Champion(opponent, dataDragon, emojis)}";
        }

        return request.DiscordUserId is { } userId ? $"{text}\n<@{userId}>" : text;
    }

    private static string Champion(MatchParticipant p, IDataDragonService dataDragon, EmojiMapper emojis)
    {
        var name = $"**{TextUtils.EscapeMarkdown(dataDragon.ChampionName(p.ChampionId, p.ChampionName))}**";
        return emojis.Champion(p.ChampionId) is { } emoji ? $"{emoji} {name}" : name;
    }

    private static string? RoleName(string? position) => position?.ToUpperInvariant() switch
    {
        "TOP" => "Top",
        "JUNGLE" => "Jungle",
        "MIDDLE" => "Mid",
        "BOTTOM" => "Bot",
        "UTILITY" => "Support",
        _ => null
    };

    private static string KdaText(MatchParticipant p)
    {
        var ratio = p.Deaths == 0
            ? "Perfect KDA"
            : string.Create(CultureInfo.InvariantCulture, $"{PerformanceScorer.Kda(p):0.00} KDA");
        return $"**{p.Kills}/{p.Deaths}/{p.Assists}**\n{ratio}";
    }

    private static string FarmText(MatchDto match, MatchParticipant p) => string.Create(CultureInfo.InvariantCulture,
        $"{PerformanceScorer.CsPerMinute(p, match):0.0} CS/min\n{PerformanceScorer.KillParticipation(p, match) * 100:0.0}% kill participation");

    private static CardField DamageField(MatchDto match, MatchParticipant p, bool remake)
    {
        var teamMaxTaken = match.Info.Participants.Where(x => x.TeamId == p.TeamId).Max(x => x.TotalDamageTaken);
        var tank = p.TotalDamageTaken > 0
                   && p.TotalDamageTaken >= 1.5 * p.TotalDamageDealtToChampions
                   && p.TotalDamageTaken >= teamMaxTaken;

        var value = tank ? p.TotalDamageTaken : p.TotalDamageDealtToChampions;
        var max = match.Info.Participants.Max(x => tank ? x.TotalDamageTaken : x.TotalDamageDealtToChampions);
        var filled = max <= 0 ? 0 : (int)Math.Round(BarSize * value / (double)max, MidpointRounding.AwayFromZero);
        filled = Math.Clamp(filled, 0, BarSize);

        var square = remake ? "⬜" : p.Win ? "🟦" : "🟥";
        var bar = string.Concat(Enumerable.Repeat(square, filled)) + new string('⬛', BarSize - filled);
        return new CardField("Damage", $"{TextUtils.Thousands(value)} {(tank ? "TANK" : "DMG")}\n{bar}");
    }

    private static string RankText(CardRank rank, EmojiMapper emojis, bool remake)
    {
        if (rank.Current is not { } current)
            return "LP non disponible (rattrapage)";
        if (current.Tier is null)
            return $"{emojis.Rank(null)} UNRANKED";

        var tier = current.Tier.ToUpperInvariant();
        var name = RankMath.IsApex(tier) || current.Rank is null ? tier : $"{tier} {current.Rank}";
        var text = $"{emojis.Rank(tier)} {name}\n{current.LeaguePoints} LP";

        if (!remake && rank.Delta is { } delta)
        {
            var signed = delta.ToString("+0;-0;+0", CultureInfo.InvariantCulture);
            text += rank.Games > 1 ? $" ({signed} sur {rank.Games} parties)" : $" ({signed})";
        }
        return text;
    }

    private static string PerformanceText(PerformanceResult performance)
    {
        var badge = performance.Badge switch
        {
            PerformanceBadge.Mvp => "👑 MVP",
            PerformanceBadge.Ace => "🔥 ACE",
            _ => $"#{performance.Position}/10"
        };
        return $"{badge}\nScore {performance.DisplayScore}/100";
    }

    private static string RunesText(MatchParticipant p, IDataDragonService dataDragon, EmojiMapper emojis)
    {
        var styles = p.Perks?.Styles;
        if (styles is null || styles.Count == 0)
            return "—";

        var lines = new List<string>();
        if (styles[0].Selections.FirstOrDefault() is { } keystone)
        {
            var name = dataDragon.RuneName(keystone.Perk);
            lines.Add(emojis.Rune(keystone.Perk) is { } emoji ? $"{emoji} {name}" : name);
        }
        if (styles.Count > 1)
            lines.Add(dataDragon.StyleName(styles[1].Style));
        return lines.Count == 0 ? "—" : string.Join('\n', lines);
    }

    private static string ItemsText(MatchParticipant p, IDataDragonService dataDragon, EmojiMapper emojis)
    {
        var items = p.Items.Select(id => (Emoji: emojis.Item(id), Id: id)).ToList();
        if (items.Count == 0)
            return "—";

        var separator = items.All(i => i.Emoji is not null) ? " " : " · ";
        var text = "";
        foreach (var (emoji, id) in items)
        {
            var next = text.Length == 0 ? "" : separator;
            next += emoji ?? TextUtils.EscapeMarkdown(dataDragon.ItemName(id));
            // On s'arrête entre deux objets : un emoji coupé s'afficherait en texte brut.
            if (text.Length + next.Length > 1022)
                return text + " …";
            text += next;
        }
        return text;
    }
}
