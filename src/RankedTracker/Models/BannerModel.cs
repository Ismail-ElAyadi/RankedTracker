namespace RankedTracker.Models;

// Tout ce que les images affichent, déjà formaté : le dessin ne calcule rien.

public enum BannerOutcome { Victory, Defeat, Remake }

public enum BadgeKind { Mvp, Ace, Place }

/// <summary>Case d'objet ; null = case vide, Url null = objet dont l'icône est inconnue.</summary>
public sealed record ItemSlot(string? Url);

public sealed record Badge(BadgeKind Kind, string Text, int Score);

/// <param name="Name">« PLATINUM II », « GRANDMASTER » ou « UNRANKED ».</param>
/// <param name="Progress">Part des 100 LP de la division ; null sans division.</param>
/// <param name="Change">« PROMOTION », « RELÉGATION » ou null.</param>
public sealed record BannerRank(string Name, string? LpText, string? EmblemUrl, double? Progress, string? Change);

/// <param name="Text">Variation signée, par exemple « +21 ».</param>
/// <param name="Sign">Signe de la variation : -1, 0 ou 1.</param>
/// <param name="GroupedGames">Renseigné quand la variation couvre plusieurs parties.</param>
public sealed record BannerLp(string Text, int Sign, bool Estimated, int? GroupedGames);

public sealed record BannerModel
{
    public required BannerOutcome Outcome { get; init; }
    public required string Queue { get; init; }
    public required string Duration { get; init; }

    public string? PortraitUrl { get; init; }
    public IReadOnlyList<string> SplashUrls { get; init; } = [];
    public int Level { get; init; }
    public IReadOnlyList<string?> SpellUrls { get; init; } = [];
    public string? KeystoneUrl { get; init; }
    public string? StyleUrl { get; init; }

    public required string ChampionName { get; init; }
    public string? Role { get; init; }
    public string? OpponentName { get; init; }
    public string? OpponentIconUrl { get; init; }

    public int Kills { get; init; }
    public int Deaths { get; init; }
    public int Assists { get; init; }
    public required string KdaRatio { get; init; }

    public IReadOnlyList<ItemSlot?> Items { get; init; } = [];
    public ItemSlot? Trinket { get; init; }

    public required string CsPerMinute { get; init; }
    public required string KillParticipation { get; init; }
    public required string DamageLabel { get; init; }
    public required string DamageValue { get; init; }
    public double DamageShare { get; init; }

    public BannerLp? Lp { get; init; }
    public BannerRank? Rank { get; init; }
    public Badge? Badge { get; init; }
}

public sealed record ScoreboardRow
{
    public required string ChampionName { get; init; }
    public string? PortraitUrl { get; init; }
    public int Level { get; init; }
    public IReadOnlyList<string?> SpellUrls { get; init; } = [];
    public required string Player { get; init; }
    public required string Kda { get; init; }
    public required string Damage { get; init; }
    public double DamageShare { get; init; }
    public required string Cs { get; init; }
    public IReadOnlyList<ItemSlot?> Items { get; init; } = [];
    public Badge? Badge { get; init; }
}

public sealed record ScoreboardTeam(bool Blue, BannerOutcome Outcome, int Kills, string Gold, IReadOnlyList<ScoreboardRow> Rows);

public sealed record ScoreboardModel(string Queue, string Duration, IReadOnlyList<ScoreboardTeam> Teams);
