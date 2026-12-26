using Microsoft.Extensions.Time.Testing;
using RankedTracker.Models;
using RankedTracker.Services;
using static RankedTracker.Tests.World;

namespace RankedTracker.Tests;

public sealed class TrackingTests : IDisposable
{
    private readonly World _w = new();

    public void Dispose() => _w.Dispose();

    private Task<RegisterResult> Register(string riotId, ulong guild = Guild) =>
        _w.Tracking.RegisterAsync(guild, riotId, RiotRegion.EUW, 42);

    [Theory]
    [InlineData("")]
    [InlineData("SansTag")]
    [InlineData("#EUW")]
    [InlineData("Nom#")]
    public async Task Invalid_riot_id(string input) =>
        Assert.Equal(RegisterStatus.InvalidRiotId, (await Register(input)).Status);

    [Fact]
    public void Riot_id_is_split_at_the_last_hash_and_trimmed()
    {
        Assert.True(RiotId.TryParse("  a#b # EUW ", out var name, out var tag));
        Assert.Equal(("a#b", "EUW"), (name, tag));
    }

    [Fact]
    public async Task Each_refusal_status()
    {
        Assert.Equal(RegisterStatus.AccountNotFound, (await Register("Nobody#EUW")).Status);

        _w.Riot.Account("Ghost", "EUW", "ghost");
        _w.Riot.NoSummoner.Add("ghost");
        Assert.Equal(RegisterStatus.NoProfileInRegion, (await Register("Ghost#EUW")).Status);

        await _w.Register();
        Assert.Equal(RegisterStatus.AlreadyTracked, (await Register("shirro0#euw")).Status);

        _w.Riot.Accounts["Ancien#EUW"] = new RiotAccount("puuid-0", "Shirro0", "EUW");
        Assert.Equal(RegisterStatus.AlreadyTracked, (await Register("Ancien#EUW")).Status);

        _w.Options.MaxPlayersPerGuild = 1;
        _w.Riot.Account("Autre", "EUW", "autre");
        Assert.Equal(RegisterStatus.LimitReached, (await Register("Autre#EUW")).Status);
    }

    [Fact]
    public async Task Registration_stores_both_queues_and_reports_missing_channel()
    {
        _w.Riot.Account("Shirro0", "EUW", "puuid-0");
        _w.Riot.Rank("puuid-0", "GOLD", "II", 50, 10, 10);

        var result = await Register("Shirro0#EUW");

        Assert.Equal(RegisterStatus.Registered, result.Status);
        Assert.False(result.HasChannel);
        var player = await _w.Player();
        Assert.Equal("GOLD", player.Ranks.Single(r => r.QueueId == 420).LastKnownTier);
        Assert.Null(player.Ranks.Single(r => r.QueueId == 440).LastKnownTier);
        Assert.Equal((ulong)42, player.DiscordUserId);
        Assert.Equal(DateTimeKind.Utc, player.RegisteredAt.Kind);
    }

    [Fact]
    public async Task Guilds_are_isolated_and_unregister_ignores_case()
    {
        await _w.Register();
        await _w.Register(guild: 2);
        await _w.Tracking.AddChannelAsync(2, 99);

        Assert.Empty(await _w.Tracking.GetChannelsAsync(Guild));
        Assert.Null(await _w.Tracking.UnregisterAsync(3, "Shirro0#EUW"));
        Assert.NotNull(await _w.Tracking.UnregisterAsync(Guild, "SHIRRO0#euw"));
        Assert.Empty(await _w.Tracking.GetPlayersAsync(Guild));
        Assert.Single(await _w.Tracking.GetPlayersAsync(2));
    }

    [Fact]
    public async Task Channels_are_added_once_and_removed()
    {
        Assert.True(await _w.Tracking.AddChannelAsync(Guild, ChannelA));
        Assert.False(await _w.Tracking.AddChannelAsync(Guild, ChannelA));
        Assert.True(await _w.Tracking.RemoveChannelAsync(ChannelA));
        Assert.False(await _w.Tracking.RemoveChannelAsync(ChannelA));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Register_and_channel_add_wake_the_synchronisation(bool register)
    {
        var time = new FakeTimeProvider();
        if (register)
            await _w.Register();
        else
            await _w.Tracking.AddChannelAsync(Guild, ChannelA);

        // Le temps n'avance pas : seul le réveil peut débloquer l'attente.
        await _w.Trigger.WaitAsync(TimeSpan.FromHours(1), time, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

        var next = _w.Trigger.WaitAsync(TimeSpan.FromHours(1), time, CancellationToken.None);
        Assert.False(next.IsCompleted);
        time.Advance(TimeSpan.FromHours(1));
        await next.WaitAsync(TimeSpan.FromSeconds(10));
    }
}
