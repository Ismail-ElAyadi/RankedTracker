using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RankedTracker.Services;
using static RankedTracker.Tests.World;

namespace RankedTracker.Tests;

public sealed class SyncTests : IDisposable
{
    private readonly World _w = new();

    public void Dispose() => _w.Dispose();

    private static string Id(long n) => $"EUW1_{n}";
    private string RankField(int card) => _w.Publisher.Sent[card].Card.Fields.Single(f => f.Name == "Rank").Value;

    /// <summary>Joueur GOLD II 50 LP (10-10), inscrit, avec un salon.</summary>
    private async Task Ready(params ulong[] channels)
    {
        _w.Riot.Rank("puuid-0", "GOLD", "II", 50, 10, 10);
        await _w.Register();
        await _w.Channels(channels.Length == 0 ? [ChannelA] : channels);
        _w.Advance(120);
    }

    [Fact]
    public async Task First_sync_posts_only_the_latest_games_oldest_first()
    {
        for (var i = 1; i <= 8; i++)
            _w.Play(i, minutesAgo: 1000 - i * 40);
        await Ready();

        await _w.Run();

        Assert.Equal([Id(6), Id(7), Id(8)], _w.Publisher.SentTo(ChannelA));
        Assert.Equal(Id(8), (await _w.Player()).LastMatchId);
    }

    [Fact]
    public async Task InitialMatchCount_zero_posts_nothing_old_but_posts_later_games()
    {
        _w.Options.InitialMatchCount = 0;
        _w.Play(1, minutesAgo: 500);
        await Ready();
        await _w.Run();
        Assert.Empty(_w.Publisher.Sent);

        _w.Advance(60);
        _w.Play(2);
        _w.Riot.Rank("puuid-0", "GOLD", "II", 70, 11, 10);
        await _w.Run();

        Assert.Equal([Id(2)], _w.Publisher.SentTo(ChannelA));
        Assert.Contains("70 LP (+20)", RankField(0));
    }

    [Fact]
    public async Task Catch_up_is_chronological_without_duplicates_even_after_restarts()
    {
        _w.Options.InitialMatchCount = 0;
        await Ready(ChannelA, ChannelB);
        _w.Play(1, minutesAgo: 90);
        _w.Play(2, minutesAgo: 60);
        _w.Play(3, minutesAgo: 30);
        _w.Riot.Rank("puuid-0", "GOLD", "II", 85, 12, 11);

        await _w.Run();
        await _w.Run();
        _w.Restart();
        await _w.Run();
        _w.Advance(600);
        _w.Restart();
        await _w.Run();

        Assert.Equal([Id(1), Id(2), Id(3)], _w.Publisher.SentTo(ChannelA));
        Assert.Equal([Id(1), Id(2), Id(3)], _w.Publisher.SentTo(ChannelB));
        Assert.Equal("LP non disponible (rattrapage)", RankField(0));
        Assert.Contains("85 LP (+35 sur 3 parties)", RankField(4));
    }

    [Fact]
    public async Task Transient_failure_on_second_channel_resumes_without_duplicating_the_first()
    {
        await Ready(ChannelA, ChannelB);
        _w.Play(1);
        _w.Riot.Rank("puuid-0", "GOLD", "II", 70, 11, 10);
        _w.Publisher.Result = (channel, _) => channel == ChannelB ? PublishResult.TransientFailure : PublishResult.Published;
        await _w.Run();
        Assert.Null((await _w.Player()).LastMatchId);
        Assert.Equal(50, (await _w.Player()).Ranks.Single(r => r.QueueId == 420).LastKnownLP);

        _w.Publisher.Result = (_, _) => PublishResult.Published;
        _w.Restart();
        await _w.Run();

        Assert.Equal([Id(1)], _w.Publisher.SentTo(ChannelA));
        Assert.Equal([Id(1)], _w.Publisher.SentTo(ChannelB));
        Assert.Contains("(+20)", RankField(1));
        Assert.Equal(Id(1), (await _w.Player()).LastMatchId);
    }

    [Fact]
    public async Task Deleted_channel_is_removed_and_the_others_are_served()
    {
        await Ready(ChannelA, ChannelB);
        _w.Play(1);
        _w.Riot.Rank("puuid-0", "GOLD", "II", 70, 11, 10);
        _w.Publisher.Result = (channel, _) => channel == ChannelA ? PublishResult.ChannelGone : PublishResult.Published;

        await _w.Run();

        Assert.Equal([ChannelB], (await _w.Tracking.GetChannelsAsync(Guild)).Select(c => c.ChannelId));
        Assert.Equal(Id(1), (await _w.Player()).LastMatchId);
    }

    [Fact]
    public async Task Forbidden_on_one_channel_does_not_block()
    {
        await Ready(ChannelA, ChannelB);
        _w.Play(1);
        _w.Riot.Rank("puuid-0", "GOLD", "II", 70, 11, 10);
        _w.Publisher.Result = (channel, _) => channel == ChannelA ? PublishResult.Forbidden : PublishResult.Published;

        await _w.Run();

        Assert.Equal(Id(1), (await _w.Player()).LastMatchId);
        Assert.Equal(2, (await _w.Tracking.GetChannelsAsync(Guild)).Count);
    }

    [Fact]
    public async Task Forbidden_everywhere_keeps_the_game_until_rights_are_back()
    {
        await Ready(ChannelA, ChannelB);
        _w.Play(1);
        _w.Riot.Rank("puuid-0", "GOLD", "II", 70, 11, 10);
        _w.Publisher.Result = (_, _) => PublishResult.Forbidden;
        await _w.Run();
        _w.Advance(60);
        await _w.Run();
        Assert.Null((await _w.Player()).LastMatchId);

        _w.Publisher.Result = (_, _) => PublishResult.Published;
        await _w.Run();

        Assert.Equal([Id(1)], _w.Publisher.SentTo(ChannelA));
        Assert.Equal([Id(1)], _w.Publisher.SentTo(ChannelB));
        Assert.Contains("(+20)", RankField(0));
    }

    [Fact]
    public async Task Game_already_delivered_earlier_is_not_held_back_by_a_forbidden_channel()
    {
        await Ready(ChannelA, ChannelB);
        _w.Play(1);
        _w.Riot.Rank("puuid-0", "GOLD", "II", 70, 11, 10);
        _w.Publisher.Result = (channel, _) => channel == ChannelA ? PublishResult.Published : PublishResult.TransientFailure;
        await _w.Run();

        _w.Publisher.Result = (_, _) => PublishResult.Forbidden;
        await _w.Run();

        Assert.Equal(Id(1), (await _w.Player()).LastMatchId);
    }

    [Fact]
    public async Task Rejected_card_is_logged_as_error_and_does_not_block_later_games()
    {
        await Ready();
        _w.Play(1, minutesAgo: 40);
        _w.Play(2, minutesAgo: 1);
        _w.Riot.Rank("puuid-0", "GOLD", "II", 90, 12, 10);
        _w.Publisher.Result = (_, card) => card.MatchId == Id(1) ? PublishResult.Rejected : PublishResult.Published;

        await _w.Run();

        Assert.Equal([Id(2)], _w.Publisher.SentTo(ChannelA));
        Assert.Equal(Id(2), (await _w.Player()).LastMatchId);
        Assert.Contains(_w.Log.Entries, e => e.Level == LogLevel.Error && e.Text.Contains(Id(1)));
    }

    [Theory]
    [InlineData("GOLD", "II", 29, 10, 11, "GOLD II\n29 LP (-21)")]
    [InlineData("GOLD", "I", 10, 11, 10, "GOLD I\n10 LP (+60)")]
    [InlineData("GOLD", "III", 75, 10, 11, "GOLD III\n75 LP (-75)")]
    [InlineData("PLATINUM", "IV", 5, 11, 10, "PLATINUM IV\n5 LP (+155)")]
    public async Task Exact_delta_after_one_game(string tier, string division, int lp, int wins, int losses, string expected)
    {
        await Ready();
        _w.Play(1);
        _w.Riot.Rank("puuid-0", tier, division, lp, wins, losses);

        await _w.Run();

        Assert.EndsWith(expected, RankField(0));
    }

    [Fact]
    public async Task Master_has_no_division_and_an_exact_delta()
    {
        _w.Riot.Rank("puuid-0", "DIAMOND", "I", 80, 10, 10);
        await _w.Register();
        await _w.Channels(ChannelA);
        _w.Advance(60);
        _w.Play(1);
        _w.Riot.Rank("puuid-0", "MASTER", "I", 12, 11, 10);

        await _w.Run();

        Assert.EndsWith("MASTER\n12 LP (+32)", RankField(0));
    }

    [Fact]
    public async Task Solo_and_flex_are_independent()
    {
        _w.Riot.Rank("puuid-0", "SILVER", "I", 40, 5, 5, queue: 440);
        await Ready();
        _w.Play(1, minutesAgo: 40);
        _w.Play(2, queue: 440);
        _w.Riot.Rank("puuid-0", "GOLD", "II", 72, 11, 10);
        _w.Riot.Rank("puuid-0", "SILVER", "I", 22, 5, 6, queue: 440);

        await _w.Run();

        Assert.EndsWith("72 LP (+22)", RankField(0));
        Assert.EndsWith("22 LP (-18)", RankField(1));
        var ranks = (await _w.Player()).Ranks;
        Assert.Equal(72, ranks.Single(r => r.QueueId == 420).LastKnownLP);
        Assert.Equal(22, ranks.Single(r => r.QueueId == 440).LastKnownLP);
    }

    [Fact]
    public async Task Publication_waits_while_League_lags_behind()
    {
        await Ready();
        _w.Play(1, minutesAgo: 1);
        await _w.Run();
        Assert.Empty(_w.Publisher.Sent);

        _w.Advance(2);
        _w.Riot.Rank("puuid-0", "GOLD", "II", 70, 11, 10);
        await _w.Run();

        Assert.EndsWith("70 LP (+20)", RankField(0));
    }

    [Fact]
    public async Task Publication_happens_without_delta_once_the_wait_is_over()
    {
        await Ready();
        _w.Play(1, minutesAgo: 1);
        await _w.Run();

        _w.Advance(_w.Options.RankSettleMinutes);
        await _w.Run();

        Assert.EndsWith("GOLD II\n50 LP", RankField(0));
    }

    [Fact]
    public async Task Decay_between_two_games_does_not_pollute_the_delta()
    {
        _w.Options.InitialMatchCount = 0;
        await Ready();
        _w.Riot.Rank("puuid-0", "GOLD", "II", 20, 10, 10);
        await _w.Run();

        _w.Advance(10);
        _w.Play(1);
        _w.Riot.Rank("puuid-0", "GOLD", "II", 45, 11, 10);
        await _w.Run();

        Assert.EndsWith("45 LP (+25)", RankField(0));
    }

    [Fact]
    public async Task Refresh_does_not_swallow_the_delta_of_a_game_not_yet_visible()
    {
        _w.Options.InitialMatchCount = 0;
        await Ready();
        _w.Riot.Rank("puuid-0", "GOLD", "II", 70, 11, 10);
        await _w.Run();

        _w.Play(1);
        await _w.Run();

        Assert.EndsWith("70 LP (+20)", RankField(0));
    }

    [Fact]
    public async Task Remake_is_posted_grey_without_delta_and_the_next_delta_is_right()
    {
        await Ready();
        _w.Play(1, remake: true);
        await _w.Run();
        Assert.Equal(MatchCardFactory.RemakeColor, _w.Publisher.Sent[0].Card.Color);
        Assert.DoesNotContain("(", RankField(0));

        _w.Advance(40);
        _w.Play(2);
        _w.Riot.Rank("puuid-0", "GOLD", "II", 31, 10, 11);
        await _w.Run();

        Assert.EndsWith("31 LP (-19)", RankField(1));
    }

    [Fact]
    public async Task Unranked_queue_is_ignored_but_the_cursor_moves()
    {
        _w.Options.InitialMatchCount = 0;
        await Ready();
        _w.Play(1, queue: 450);

        await _w.Run();

        Assert.Empty(_w.Publisher.Sent);
        Assert.Equal(Id(1), (await _w.Player()).LastMatchId);
    }

    [Fact]
    public async Task Missing_latest_game_is_retried_at_the_next_pass()
    {
        await Ready();
        _w.Play(1, minutesAgo: 60);
        _w.Play(2, minutesAgo: 20);
        _w.Riot.Missing.Add(Id(2));
        await _w.Run();
        Assert.Equal([Id(1)], _w.Publisher.SentTo(ChannelA));

        _w.Riot.Missing.Clear();
        _w.Advance(15);
        await _w.Run();

        Assert.Equal([Id(1), Id(2)], _w.Publisher.SentTo(ChannelA));
    }

    [Theory]
    [InlineData(200, 130)]
    [InlineData(50, 50)]
    public async Task Backlog_over_100_is_paged_and_capped_to_the_most_recent(int cap, int expected)
    {
        _w.Options.MaxCatchUpMatches = cap;
        _w.Options.InitialMatchCount = 1;
        _w.Play(1000, minutesAgo: 6000);
        await Ready();
        await _w.Run();
        _w.Publisher.Sent.Clear();
        _w.Advance(5000);
        for (var i = 1; i <= 130; i++)
            _w.Play(1000 + i, minutesAgo: (131 - i) * 30);

        await _w.Run();

        var sent = _w.Publisher.SentTo(ChannelA).ToList();
        Assert.Equal(Enumerable.Range(1131 - expected, expected).Select(i => Id(i)), sent);
    }

    [Fact]
    public async Task Two_tracked_players_in_one_game_each_get_a_card()
    {
        var match = _w.Play(1, minutesAgo: 30);
        await _w.Register();
        await _w.Register("Adc", "puuid-3");
        await _w.Channels(ChannelA);
        Assert.NotNull(match.FindParticipant("puuid-3"));

        await _w.Run();
        await _w.Run();

        Assert.Equal(["Adc#EUW", "Shirro0#EUW"], _w.Publisher.Sent.Select(s => s.Card.PlayerName).Order());
    }

    [Fact]
    public async Task Unregister_during_a_pass_stops_quietly_and_does_not_recreate_the_player()
    {
        await Ready(ChannelA, ChannelB);
        _w.Play(1, minutesAgo: 60);
        _w.Play(2, minutesAgo: 20);
        _w.Publisher.BeforeReturn = () => _w.Tracking.UnregisterAsync(Guild, "Shirro0#EUW");

        await _w.Run();

        Assert.Equal(1, _w.Publisher.Attempts);
        Assert.Empty(await _w.Tracking.GetPlayersAsync(Guild));
        await using var db = _w.Db.CreateDbContext();
        Assert.Empty(await db.Ranks.ToListAsync());
        Assert.DoesNotContain(_w.Log.Entries, e => e.Level >= LogLevel.Error);
    }

    [Fact]
    public async Task Nothing_moves_without_a_channel_then_everything_is_caught_up()
    {
        _w.Options.InitialMatchCount = 0;
        await _w.Register();
        _w.Advance(120);
        _w.Play(1, minutesAgo: 60);
        _w.Play(2, minutesAgo: 20);
        await _w.Run();
        Assert.Equal(0, _w.Riot.IdCalls);
        Assert.Null((await _w.Player()).LastMatchId);

        await _w.Channels(ChannelA);
        await _w.Run();

        Assert.Equal([Id(1), Id(2)], _w.Publisher.SentTo(ChannelA));
    }

    [Fact]
    public async Task Invalid_key_stops_the_pass_but_another_error_does_not()
    {
        await _w.Register();
        await _w.Register("Adc", "puuid-3");
        await _w.Channels(ChannelA);
        _w.Play(1, minutesAgo: 30);

        _w.Riot.FailFor = puuid => puuid == "puuid-0" ? new RiotAuthException() : null;
        await _w.Run();
        Assert.Empty(_w.Publisher.Sent);
        Assert.Contains("Clé API Riot", _w.Log.All);

        _w.Riot.FailFor = puuid => puuid == "puuid-0" ? new RiotApiException("panne") : null;
        await _w.Run();
        Assert.Equal(["Adc#EUW"], _w.Publisher.Sent.Select(s => s.Card.PlayerName));
    }

    [Fact]
    public async Task Unreadable_puuid_is_resolved_again_and_nothing_is_posted_twice()
    {
        await Ready();
        _w.Play(1);
        _w.Riot.Rank("puuid-0", "GOLD", "II", 70, 11, 10);
        await _w.Run();

        _w.Riot.Matches[Id(1)].Info.Participants[0].Puuid = "puuid-new";
        _w.Riot.Account("Shirro0", "EUW", "puuid-new");
        _w.Riot.FailFor = puuid => puuid == "puuid-0" ? new RiotBadPuuidException() : null;
        await _w.Run();
        await _w.Run();

        Assert.Equal("puuid-new", (await _w.Tracking.GetPlayersAsync(Guild)).Single().Puuid);
        Assert.Equal(1, _w.Publisher.Attempts);
        await using var db = _w.Db.CreateDbContext();
        Assert.Equal("puuid-new", (await db.PostedMatches.SingleAsync()).Puuid);
    }

    [Fact]
    public async Task Riot_id_change_is_picked_up_from_the_match()
    {
        await Ready();
        var match = _w.Play(1);
        match.Info.Participants[0].RiotIdGameName = "NouveauNom";
        match.Info.Participants[0].RiotIdTagline = "FR";

        _w.Advance(30);
        await _w.Run();

        Assert.Equal("NouveauNom#FR", _w.Publisher.Sent[0].Card.PlayerName);
        Assert.Equal("NouveauNom#FR", (await _w.Player()).RiotId);
        Assert.NotNull(await _w.Tracking.UnregisterAsync(Guild, "nouveaunom#fr"));
    }
}
