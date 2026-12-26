namespace RankedTracker.Models;

public sealed record RiotAccount(string Puuid, string? GameName, string? TagLine);

public sealed record RiotSummoner(string Puuid, int ProfileIconId);

public sealed record LeagueEntry(string QueueType, string? Tier, string? Rank, int LeaguePoints, int Wins, int Losses);

public sealed class MatchDto
{
    public MatchMetadata Metadata { get; set; } = new();
    public MatchInfo Info { get; set; } = new();

    public DateTime EndedAtUtc => Info.GameEndTimestamp is { } end
        ? DateTimeOffset.FromUnixTimeMilliseconds(end).UtcDateTime
        : DateTimeOffset.FromUnixTimeMilliseconds(Info.GameCreation).UtcDateTime + Duration;

    /// <summary>Sans gameEndTimestamp (anciennes parties), Riot donne la durée en millisecondes.</summary>
    public TimeSpan Duration => Info.GameEndTimestamp is null
        ? TimeSpan.FromMilliseconds(Info.GameDuration)
        : TimeSpan.FromSeconds(Info.GameDuration);

    public bool IsRemake => Info.Participants.Any(p => p.GameEndedInEarlySurrender);

    public MatchParticipant? FindParticipant(string puuid) => Info.Participants.FirstOrDefault(p => p.Puuid == puuid);
}

public sealed class MatchMetadata
{
    public string MatchId { get; set; } = "";
}

public sealed class MatchInfo
{
    public long GameCreation { get; set; }
    public long GameDuration { get; set; }
    public long? GameEndTimestamp { get; set; }
    public int QueueId { get; set; }
    public List<MatchParticipant> Participants { get; set; } = [];
}

public sealed class MatchParticipant
{
    public string Puuid { get; set; } = "";
    public int ParticipantId { get; set; }
    public string? RiotIdGameName { get; set; }
    public string? RiotIdTagline { get; set; }
    public string? SummonerName { get; set; }
    public int ChampionId { get; set; }
    public string ChampionName { get; set; } = "";
    public int TeamId { get; set; }
    public string? TeamPosition { get; set; }
    public bool Win { get; set; }
    public int Kills { get; set; }
    public int Deaths { get; set; }
    public int Assists { get; set; }
    public int TotalMinionsKilled { get; set; }
    public int NeutralMinionsKilled { get; set; }
    public int TotalDamageDealtToChampions { get; set; }
    public int TotalDamageTaken { get; set; }
    public int VisionScore { get; set; }
    public int PentaKills { get; set; }
    public bool GameEndedInEarlySurrender { get; set; }
    public int Item0 { get; set; }
    public int Item1 { get; set; }
    public int Item2 { get; set; }
    public int Item3 { get; set; }
    public int Item4 { get; set; }
    public int Item5 { get; set; }
    public int Item6 { get; set; }
    public MatchPerks? Perks { get; set; }
    public int ChampLevel { get; set; }
    public int Summoner1Id { get; set; }
    public int Summoner2Id { get; set; }
    public int GoldEarned { get; set; }

    public int CreepScore => TotalMinionsKilled + NeutralMinionsKilled;

    public IEnumerable<int> Items => new[] { Item0, Item1, Item2, Item3, Item4, Item5, Item6 }.Where(id => id > 0);
}

public sealed class MatchPerks
{
    public List<PerkStyle> Styles { get; set; } = [];
}

public sealed class PerkStyle
{
    public string? Description { get; set; }
    public int Style { get; set; }
    public List<PerkSelection> Selections { get; set; } = [];
}

public sealed class PerkSelection
{
    public int Perk { get; set; }
}
