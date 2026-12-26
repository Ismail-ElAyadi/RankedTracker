using RankedTracker.Models;

namespace RankedTracker.Data;

public sealed class TrackedPlayer
{
    public int Id { get; set; }
    public ulong GuildId { get; set; }
    public string Puuid { get; set; } = "";
    public string GameName { get; set; } = "";
    public string TagLine { get; set; } = "";
    public RiotRegion Region { get; set; }
    public ulong? DiscordUserId { get; set; }
    public int ProfileIconId { get; set; }
    public string? LastMatchId { get; set; }
    public DateTime? LastMatchEndedAt { get; set; }
    public DateTime? LastSyncTimestamp { get; set; }
    public DateTime? LastRankCheckAt { get; set; }
    public DateTime RegisteredAt { get; set; }
    public List<PlayerRank> Ranks { get; set; } = [];

    public string RiotId => $"{GameName}#{TagLine}";
}

public sealed class PlayerRank
{
    public int PlayerId { get; set; }
    public int QueueId { get; set; }
    public string? LastKnownTier { get; set; }
    public string? LastKnownRank { get; set; }
    public int LastKnownLP { get; set; }
    public int Wins { get; set; }
    public int Losses { get; set; }

    public RankSnapshot ToSnapshot() => new(LastKnownTier, LastKnownRank, LastKnownLP, Wins, Losses);

    public static PlayerRank From(int queueId, RankSnapshot snapshot) => new()
    {
        QueueId = queueId,
        LastKnownTier = snapshot.Tier,
        LastKnownRank = snapshot.Rank,
        LastKnownLP = snapshot.LeaguePoints,
        Wins = snapshot.Wins,
        Losses = snapshot.Losses
    };
}

public sealed class TrackedChannel
{
    public ulong ChannelId { get; set; }
    public ulong GuildId { get; set; }
    public ulong? WebhookId { get; set; }
    public string? WebhookToken { get; set; }
}

public sealed class PostedMatch
{
    public string MatchId { get; set; } = "";
    public ulong ChannelId { get; set; }
    public string Puuid { get; set; } = "";
    public DateTime PostedAt { get; set; }
}
