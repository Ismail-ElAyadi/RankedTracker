using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using RankedTracker.Configuration;
using RankedTracker.Data;
using RankedTracker.Models;
using RankedTracker.Services;
using RankedTracker.Services.Rendering;

namespace RankedTracker.Tests;

/// <summary>Vraie base SQLite dans un fichier temporaire.</summary>
public sealed class TestDb : IDbContextFactory<BotDbContext>, IDisposable
{
    private readonly bool _owner;

    public TestDb(string? path = null)
    {
        _owner = path is null;
        Path = path ?? System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"rt-{Guid.NewGuid():N}.db");
        using var db = CreateDbContext();
        db.Database.EnsureCreated();
    }

    public string Path { get; }

    public BotDbContext CreateDbContext() => new(new DbContextOptionsBuilder<BotDbContext>()
        .UseSqlite(new SqliteConnectionStringBuilder { DataSource = Path, ForeignKeys = true, Pooling = false }.ToString())
        .Options);

    public void Dispose()
    {
        if (_owner)
            File.Delete(Path);
    }
}

public sealed class ListLogger<T> : ILogger<T>
{
    public ConcurrentQueue<(LogLevel Level, string Text)> Entries { get; } = new();
    public string All => string.Join('\n', Entries.Select(e => e.Text));
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter) => Entries.Enqueue((logLevel, formatter(state, exception) + exception));
}

public sealed class FakeRiot : IRiotApiClient
{
    public Dictionary<string, RiotAccount> Accounts { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> NoSummoner { get; } = [];
    public Dictionary<string, List<LeagueEntry>> Leagues { get; } = [];
    public Dictionary<string, MatchDto> Matches { get; } = [];
    /// <summary>Parties listées mais dont le détail répond 404.</summary>
    public HashSet<string> Missing { get; } = [];
    public Func<string, Exception?> FailFor { get; set; } = _ => null;
    public int IdCalls { get; private set; }

    public void Account(string gameName, string tagLine, string puuid) =>
        Accounts[$"{gameName}#{tagLine}"] = new RiotAccount(puuid, gameName, tagLine);

    public void Rank(string puuid, string tier, string division, int lp, int wins, int losses, int queue = 420)
    {
        if (!Leagues.TryGetValue(puuid, out var list))
            Leagues[puuid] = list = [];
        list.RemoveAll(e => e.QueueType == Queues.LeagueType(queue));
        list.Add(new LeagueEntry(Queues.LeagueType(queue), tier, division, lp, wins, losses));
    }

    public void Add(params MatchDto[] matches)
    {
        foreach (var match in matches)
            Matches[match.Metadata.MatchId] = match;
    }

    public Task<RiotAccount?> GetAccountByRiotIdAsync(RiotRegion region, string gameName, string tagLine, CancellationToken ct = default) =>
        Task.FromResult(Accounts.GetValueOrDefault($"{gameName}#{tagLine}"));

    public Task<RiotSummoner?> GetSummonerByPuuidAsync(RiotRegion region, string puuid, CancellationToken ct = default) =>
        Task.FromResult(NoSummoner.Contains(puuid) ? null : new RiotSummoner(puuid, 29));

    public Task<IReadOnlyList<LeagueEntry>> GetLeagueEntriesByPuuidAsync(RiotRegion region, string puuid, CancellationToken ct = default)
    {
        Check(puuid);
        return Task.FromResult<IReadOnlyList<LeagueEntry>>(Leagues.TryGetValue(puuid, out var list) ? list.ToList() : []);
    }

    public Task<IReadOnlyList<string>> GetMatchIdsAsync(RiotRegion region, string puuid, int start, int count, long? startTime,
        CancellationToken ct = default)
    {
        Check(puuid);
        IdCalls++;
        Assert.InRange(count, 0, 100);
        // Comme Riot : startTime porte sur le début de la partie.
        IReadOnlyList<string> ids = Matches.Values
            .Where(m => m.FindParticipant(puuid) is not null)
            .Where(m => startTime is null || m.Info.GameCreation / 1000 >= startTime)
            .OrderByDescending(m => m.Info.GameCreation)
            .Skip(start).Take(count)
            .Select(m => m.Metadata.MatchId)
            .ToList();
        return Task.FromResult(ids);
    }

    public Task<MatchDto?> GetMatchAsync(RiotRegion region, string matchId, CancellationToken ct = default) =>
        Task.FromResult(Missing.Contains(matchId) ? null : Matches.GetValueOrDefault(matchId));

    private void Check(string puuid)
    {
        if (FailFor(puuid) is { } failure)
            throw failure;
    }
}

public sealed class FakePublisher : IMatchPublisher
{
    public List<(ulong Channel, MatchCard Card)> Sent { get; } = [];
    public int Attempts { get; private set; }
    public Func<ulong, MatchCard, PublishResult> Result { get; set; } = (_, _) => PublishResult.Published;
    public Func<Task>? BeforeReturn { get; set; }

    public IEnumerable<string> SentTo(ulong channel) => Sent.Where(s => s.Channel == channel).Select(s => s.Card.MatchId);

    public async Task<PublishResult> PublishAsync(TrackedChannel channel, MatchCard card, CancellationToken ct = default)
    {
        Attempts++;
        var result = Result(channel.ChannelId, card);
        if (result == PublishResult.Published)
            Sent.Add((channel.ChannelId, card));
        if (BeforeReturn is not null)
            await BeforeReturn();
        return result;
    }
}

public sealed class FakeDataDragon : IDataDragonService
{
    public Task RefreshAsync(CancellationToken ct = default) => Task.CompletedTask;
    public string ChampionName(int championId, string fallback) => fallback;
    public string? ChampionIconUrl(int championId) => $"https://ddragon.leagueoflegends.com/champion/{championId}.png";
    public string ItemName(int itemId) => $"Item {itemId}";
    public string RuneName(int runeId) => $"Rune {runeId}";
    public string StyleName(int styleId) => $"Arbre {styleId}";
    public string? ProfileIconUrl(int profileIconId) => null;
    public string? ItemIconUrl(int itemId) => $"https://ddragon.leagueoflegends.com/item/{itemId}.png";
    public string? SpellIconUrl(int spellId) => $"https://ddragon.leagueoflegends.com/spell/{spellId}.png";
    public string? RuneIconUrl(int runeId) => $"https://ddragon.leagueoflegends.com/rune/{runeId}.png";
    public string? StyleIconUrl(int styleId) => $"https://ddragon.leagueoflegends.com/style/{styleId}.png";
    public IReadOnlyList<string> ChampionSplashUrls(int championId) =>
        [$"https://ddragon.leagueoflegends.com/centered/{championId}.jpg", $"https://ddragon.leagueoflegends.com/splash/{championId}.jpg"];
}

public static class Matches
{
    public static MatchDto Fixture() => JsonSerializer.Deserialize<MatchDto>(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "match.json")),
        new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

    /// <summary>La fixture, rejouée avec un autre identifiant, une autre fin et les PUUID voulus en tête.</summary>
    public static MatchDto At(long number, DateTime endUtc, string puuid = "puuid-0", int queue = 420,
        bool remake = false, string prefix = "EUW1", int durationSeconds = 1539)
    {
        var match = Fixture();
        match.Metadata.MatchId = $"{prefix}_{number}";
        match.Info.QueueId = queue;
        match.Info.GameDuration = durationSeconds;
        match.Info.GameEndTimestamp = new DateTimeOffset(endUtc, TimeSpan.Zero).ToUnixTimeMilliseconds();
        match.Info.GameCreation = match.Info.GameEndTimestamp.Value - durationSeconds * 1000L;
        match.Info.Participants[0].Puuid = puuid;
        match.Info.Participants[0].GameEndedInEarlySurrender = remake;
        return match;
    }
}

/// <summary>Un bot complet moins Discord et Riot.</summary>
public sealed class World : IDisposable
{
    public const ulong Guild = 1, ChannelA = 10, ChannelB = 11;

    public TestDb Db { get; } = new();
    public FakeRiot Riot { get; } = new();
    public FakePublisher Publisher { get; } = new();
    public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 3, 1, 12, 0, 0, TimeSpan.Zero));
    public TrackingOptions Options { get; } = new();
    public ListLogger<MatchSyncService> Log { get; } = new();
    public SyncTrigger Trigger { get; } = new();
    public TrackingService Tracking { get; private set; } = null!;
    public MatchSyncService Sync { get; private set; } = null!;

    public World() => Restart();

    public DateTime Now => Time.GetUtcNow().UtcDateTime;

    /// <summary>Nouvelles instances sur le même fichier, comme après un arrêt du bot.</summary>
    public void Restart()
    {
        var database = new TestDb(Db.Path);
        var options = Microsoft.Extensions.Options.Options.Create(Options);
        Tracking = new TrackingService(database, Riot, options, Trigger, Time);
        Sync = new MatchSyncService(database, Riot, Publisher, new FakeDataDragon(), new EmojiMapper(), options, Time, Log);
    }

    public Task Run() => Sync.SyncAllAsync();

    public async Task<TrackedPlayer> Register(string name = "Shirro0", string puuid = "puuid-0", ulong guild = Guild)
    {
        Riot.Account(name, "EUW", puuid);
        var result = await Tracking.RegisterAsync(guild, $"{name}#EUW", RiotRegion.EUW, null);
        Assert.Equal(RegisterStatus.Registered, result.Status);
        return result.Player!;
    }

    public async Task Channels(params ulong[] ids)
    {
        foreach (var id in ids)
            await Tracking.AddChannelAsync(Guild, id);
    }

    public async Task<TrackedPlayer> Player(string puuid = "puuid-0")
    {
        await using var db = Db.CreateDbContext();
        return await db.Players.Include(p => p.Ranks).SingleAsync(p => p.Puuid == puuid);
    }

    /// <summary>Partie finie il y a <paramref name="minutesAgo"/> minutes.</summary>
    public MatchDto Play(long number, int minutesAgo = 0, string puuid = "puuid-0", int queue = 420, bool remake = false)
    {
        var match = Matches.At(number, Now.AddMinutes(-minutesAgo), puuid, queue, remake);
        Riot.Add(match);
        return match;
    }

    public void Advance(int minutes) => Time.Advance(TimeSpan.FromMinutes(minutes));

    public void Dispose() => Db.Dispose();
}

public sealed class FakeRenderer : IMatchImageRenderer
{
    public byte[]? Result { get; set; } = [0x89, (byte)'P', (byte)'N', (byte)'G', 1, 2, 3, 4, 5];
    public int Banners { get; private set; }

    public Task<byte[]?> RenderBannerAsync(BannerModel model, CancellationToken ct = default)
    {
        Banners++;
        return Task.FromResult(Result);
    }

    public Task<byte[]?> RenderScoreboardAsync(ScoreboardModel model, CancellationToken ct = default) => Task.FromResult(Result);
}
