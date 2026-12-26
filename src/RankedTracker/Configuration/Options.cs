namespace RankedTracker.Configuration;

public sealed class DiscordOptions
{
    public const string Section = "Discord";
    public const string ExampleToken = "VOTRE_TOKEN_DISCORD";

    public string Token { get; set; } = "";
    public ulong? DevGuildId { get; set; }
}

public sealed class RiotOptions
{
    public const string Section = "Riot";
    public const string ExampleApiKey = "RGAPI-VOTRE-CLE";

    public string ApiKey { get; set; } = "";
    public int RequestsPerSecond { get; set; } = 20;
    public int RequestsPerTwoMinutes { get; set; } = 100;
    public int MaxRetries { get; set; } = 5;
}

public sealed class TrackingOptions
{
    public const string Section = "Tracking";
    public const string DefaultMatchPageUrlTemplate = "https://dpm.lol/{gameName}-{tagLine}?match={gameId}";
    /// <summary>Défaut de la version 1.0, recopié dans les appsettings.json existants.</summary>
    public const string LegacyMatchPageUrlTemplate = "https://www.leagueofgraphs.com/match/{region}/{gameId}";

    public int PollIntervalMinutes { get; set; } = 2;
    public int InitialMatchCount { get; set; } = 3;
    public int MaxCatchUpMatches { get; set; } = 50;
    public int RankSettleMinutes { get; set; } = 10;
    public int RankRefreshMinutes { get; set; } = 60;
    public int MaxPlayersPerGuild { get; set; } = 50;
    public string DatabasePath { get; set; } = "botdata.db";
    public string DataDragonLocale { get; set; } = "fr_FR";
    public string MatchPageUrlTemplate { get; set; } = DefaultMatchPageUrlTemplate;
    public bool BannerEnabled { get; set; } = true;
}
