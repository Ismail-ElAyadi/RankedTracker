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
            DamageField(match, player, remake)
        };
        if (RankText(request.Rank, emojis, remake) is { } rankText)
            fields.Add(new CardField("Rank", rankText));
        if (!remake)
            fields.Add(new CardField("Performance", PerformanceText(performance)));
        fields.Add(new CardField("Runes", RunesText(player, dataDragon, emojis)));
        // Les objets vont dans la description : les champs tiennent ainsi sur deux rangées.
        var description = Description(request, dataDragon, emojis, remake) + "\n" + ItemsText(player, dataDragon, emojis);

        var banner = Banner(request, performance, dataDragon, remake);
        var gameId = RiotRegions.TrySplitMatchId(match.Metadata.MatchId, out _, out var number)
            ? number.ToString(CultureInfo.InvariantCulture)
            : "partie";

        var championIcon = dataDragon.ChampionIconUrl(player.ChampionId);
        return new MatchCard
        {
            MatchId = match.Metadata.MatchId,
            PlayerName = $"{request.GameName}#{request.TagLine}",
            AvatarUrl = championIcon,
            Title = $"{TextUtils.Duration(match.Duration)} • {Queues.Label(match.Info.QueueId)}",
            Color = remake ? RemakeColor : player.Win ? VictoryColor : DefeatColor,
            Description = description,
            ThumbnailUrl = championIcon,
            Timestamp = new DateTimeOffset(match.EndedAtUtc, TimeSpan.Zero),
            Fields = fields,
            Footer = FlavorTextProvider.Get(match, player, performance.Badge),
            MatchPageUrl = MatchPageUrl(request.MatchPageUrlTemplate, request.Region, match.Metadata.MatchId,
                request.GameName, request.TagLine),
            Banner = banner,
            Content = Content(banner, request.DiscordUserId),
            AltText = TextUtils.Truncate(AltText(banner, player, dataDragon), 1024),
            FileName = $"match-{gameId}.png"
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
            var opponent = Opponent(match, player);
            if (opponent is not null)
                text += $" vs {Champion(opponent, dataDragon, emojis)}";
        }

        return request.DiscordUserId is { } userId ? $"{text}\n<@{userId}>" : text;
    }

    private static MatchParticipant? Opponent(MatchDto match, MatchParticipant player) =>
        match.Info.Participants.FirstOrDefault(p =>
            p.TeamId != player.TeamId && string.Equals(p.TeamPosition, player.TeamPosition, StringComparison.OrdinalIgnoreCase));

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
        return $"**{p.Kills}/{p.Deaths}/{p.Assists}**\n{KdaRatio(p)}";
    }

    private static string KdaRatio(MatchParticipant p) => p.Deaths == 0
        ? "Perfect KDA"
        : string.Create(CultureInfo.InvariantCulture, $"{PerformanceScorer.Kda(p):0.00} KDA");

    private static string FarmText(MatchDto match, MatchParticipant p) => string.Create(CultureInfo.InvariantCulture,
        $"{PerformanceScorer.CsPerMinute(p, match):0.0} CS/min\n{PerformanceScorer.KillParticipation(p, match) * 100:0.0}% kill participation");

    public static (bool Tank, int Value, int Max) Damage(MatchDto match, MatchParticipant p)
    {
        var teamMaxTaken = match.Info.Participants.Where(x => x.TeamId == p.TeamId).Max(x => x.TotalDamageTaken);
        var tank = p.TotalDamageTaken > 0
                   && p.TotalDamageTaken >= 1.5 * p.TotalDamageDealtToChampions
                   && p.TotalDamageTaken >= teamMaxTaken;

        var value = tank ? p.TotalDamageTaken : p.TotalDamageDealtToChampions;
        var max = match.Info.Participants.Max(x => tank ? x.TotalDamageTaken : x.TotalDamageDealtToChampions);
        return (tank, value, max);
    }

    private static CardField DamageField(MatchDto match, MatchParticipant p, bool remake)
    {
        var (tank, value, max) = Damage(match, p);
        var filled = max <= 0 ? 0 : (int)Math.Round(BarSize * value / (double)max, MidpointRounding.AwayFromZero);
        filled = Math.Clamp(filled, 0, BarSize);

        var square = remake ? "⬜" : p.Win ? "🟦" : "🟥";
        var bar = string.Concat(Enumerable.Repeat(square, filled)) + new string('⬛', BarSize - filled);
        return new CardField("Damage", $"{TextUtils.Thousands(value)} {(tank ? "TANK" : "DMG")}\n{bar}");
    }

    /// <summary>Null quand il n'y a rien à dire : ni rang ni variation connus.</summary>
    private static string? RankText(CardRank rank, EmojiMapper emojis, bool remake)
    {
        var delta = remake || rank.Delta is null ? null : Signed(rank.Delta.Value);
        if (delta is not null && rank.Estimated)
            delta = $"≈ {delta}";

        if (rank.Current is not { } current)
            return delta is null ? null : $"{delta} LP";
        if (current.Tier is null)
            return $"{emojis.Rank(null)} UNRANKED";

        var tier = current.Tier.ToUpperInvariant();
        var text = $"{emojis.Rank(tier)} {TierName(current)}\n{current.LeaguePoints} LP";

        if (delta is not null)
            text += rank.Games > 1 ? $" ({delta} sur {rank.Games} parties)" : $" ({delta})";
        if (!remake && ChangeLabel(rank.Change) is { } change)
            text += $"\n{change}";
        return text;
    }

    private static string Signed(int value) => value.ToString("+0;−0;0", CultureInfo.InvariantCulture).Replace('−', '-');

    private static string TierName(RankSnapshot current)
    {
        var tier = current.Tier!.ToUpperInvariant();
        return RankMath.IsApex(tier) || current.Rank is null ? tier : $"{tier} {current.Rank}";
    }

    private static string? ChangeLabel(RankChange change) => change switch
    {
        RankChange.Promotion => "PROMOTION",
        RankChange.Demotion => "RELÉGATION",
        _ => null
    };

    private const string EmblemRoot =
        "https://raw.communitydragon.org/latest/plugins/rcp-fe-lol-static-assets/global/default/images/ranked-emblem";

    private static BannerModel Banner(CardRequest request, PerformanceResult performance, IDataDragonService dataDragon,
        bool remake)
    {
        var (match, player) = (request.Match, request.Player);
        var opponent = RoleName(player.TeamPosition) is null ? null : Opponent(match, player);
        var damage = Damage(match, player);
        var styles = player.Perks?.Styles;
        var keystone = styles?.FirstOrDefault()?.Selections.FirstOrDefault();

        return new BannerModel
        {
            Outcome = remake ? BannerOutcome.Remake : player.Win ? BannerOutcome.Victory : BannerOutcome.Defeat,
            Queue = match.Info.QueueId == Queues.Flex ? "Flex" : "Solo/Duo",
            Duration = Clock(match.Duration),
            PortraitUrl = dataDragon.ChampionIconUrl(player.ChampionId),
            SplashUrls = dataDragon.ChampionSplashUrls(player.ChampionId),
            Level = player.ChampLevel,
            SpellUrls = [dataDragon.SpellIconUrl(player.Summoner1Id), dataDragon.SpellIconUrl(player.Summoner2Id)],
            KeystoneUrl = keystone is null ? null : dataDragon.RuneIconUrl(keystone.Perk),
            StyleUrl = styles is { Count: > 1 } ? dataDragon.StyleIconUrl(styles[1].Style) : null,
            ChampionName = dataDragon.ChampionName(player.ChampionId, player.ChampionName),
            Role = RoleName(player.TeamPosition),
            OpponentName = opponent is null ? null : dataDragon.ChampionName(opponent.ChampionId, opponent.ChampionName),
            OpponentIconUrl = opponent is null ? null : dataDragon.ChampionIconUrl(opponent.ChampionId),
            Kills = player.Kills,
            Deaths = player.Deaths,
            Assists = player.Assists,
            KdaRatio = KdaRatio(player),
            Items = new[] { player.Item0, player.Item1, player.Item2, player.Item3, player.Item4, player.Item5 }
                .Select(id => Slot(id, dataDragon)).ToList(),
            Trinket = Slot(player.Item6, dataDragon),
            CsPerMinute = PerformanceScorer.CsPerMinute(player, match).ToString("0.0", CultureInfo.InvariantCulture),
            KillParticipation = (PerformanceScorer.KillParticipation(player, match) * 100)
                .ToString("0", CultureInfo.InvariantCulture) + "%",
            DamageLabel = damage.Tank ? "TANK" : "DMG",
            DamageValue = TextUtils.Thousands(damage.Value),
            DamageShare = damage.Max <= 0 ? 0 : Math.Clamp(damage.Value / (double)damage.Max, 0, 1),
            Lp = Lp(request.Rank, remake),
            Rank = Rank(request.Rank, remake),
            Badge = remake ? null : BadgeFor(performance)
        };
    }

    public static ItemSlot? Slot(int itemId, IDataDragonService dataDragon) =>
        itemId <= 0 ? null : new ItemSlot(dataDragon.ItemIconUrl(itemId));

    public static Badge BadgeFor(PerformanceResult performance) => performance.Badge switch
    {
        PerformanceBadge.Mvp => new Badge(BadgeKind.Mvp, "MVP", performance.DisplayScore),
        PerformanceBadge.Ace => new Badge(BadgeKind.Ace, "ACE", performance.DisplayScore),
        _ => new Badge(BadgeKind.Place, $"#{performance.Position}", performance.DisplayScore)
    };

    public static string Clock(TimeSpan duration) =>
        string.Create(CultureInfo.InvariantCulture, $"{(int)duration.TotalMinutes}:{duration.Seconds:00}");

    private static BannerLp? Lp(CardRank rank, bool remake)
    {
        if (remake || rank.Delta is not { } delta)
            return null;
        // Vrai signe moins : à cette taille le trait d'union paraît chétif.
        var text = delta.ToString("+0;−0;0", CultureInfo.InvariantCulture);
        return new BannerLp(text, Math.Sign(delta), rank.Estimated, rank.Games > 1 ? rank.Games : null);
    }

    private static BannerRank? Rank(CardRank rank, bool remake)
    {
        if (rank.Current is not { } current)
            return null;
        if (current.Tier is null)
            return new BannerRank("UNRANKED", null, null, null, null);

        var tier = current.Tier.ToUpperInvariant();
        return new BannerRank(
            TierName(current),
            string.Create(CultureInfo.InvariantCulture, $"{current.LeaguePoints} LP"),
            $"{EmblemRoot}/emblem-{tier.ToLowerInvariant()}.png",
            RankMath.IsApex(tier) ? null : Math.Clamp(current.LeaguePoints / 100.0, 0, 1),
            remake ? null : ChangeLabel(rank.Change));
    }

    private static string? LpSummary(BannerLp? lp)
    {
        if (lp is null)
            return null;
        var text = $"{(lp.Estimated ? "≈ " : "")}{lp.Text.Replace('−', '-')} LP";
        return lp.GroupedGames is { } games ? $"{text} · {games} parties" : text;
    }

    private static string Content(BannerModel banner, ulong? userId)
    {
        var champion = TextUtils.EscapeMarkdown(banner.ChampionName);
        if (banner.OpponentName is { } opponent)
            champion += $" vs {TextUtils.EscapeMarkdown(opponent)}";

        var lp = LpSummary(banner.Lp);
        var parts = new[]
        {
            $"**{banner.Outcome.ToString().ToUpperInvariant()}**",
            lp is null ? null : $"**{lp}**",
            champion,
            userId is { } id ? $"<@{id}>" : null
        };
        return string.Join(" · ", parts.Where(p => p is not null));
    }

    private static string AltText(BannerModel banner, MatchParticipant player, IDataDragonService dataDragon)
    {
        var champion = banner.ChampionName;
        if (banner.Role is not null)
            champion += $" ({banner.Role})";
        if (banner.OpponentName is not null)
            champion += $" vs {banner.OpponentName}";

        var rank = banner.Rank is null ? null
            : string.Join(' ', new[] { banner.Rank.Name, banner.Rank.LpText, banner.Rank.Change }.Where(x => x is not null));
        var items = player.Items.Select(dataDragon.ItemName).ToList();

        var parts = new[]
        {
            banner.Outcome.ToString().ToUpperInvariant(),
            $"{banner.Queue} {banner.Duration}",
            champion,
            $"KDA {banner.Kills}/{banner.Deaths}/{banner.Assists}",
            $"{banner.CsPerMinute} CS/min, KP {banner.KillParticipation}, {banner.DamageLabel} {banner.DamageValue}",
            LpSummary(banner.Lp),
            rank,
            banner.Badge is { } badge ? $"{badge.Text}, score {badge.Score}" : null,
            items.Count == 0 ? null : "Objets : " + string.Join(", ", items)
        };
        return string.Join(". ", parts.Where(p => p is not null)) + ".";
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
