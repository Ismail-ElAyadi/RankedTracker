using RankedTracker.Models;
using RankedTracker.Services;
using static RankedTracker.Tests.World;

namespace RankedTracker.Tests;

public sealed class LpEstimatorTests
{
    private static bool[] Results(string text) => text.Select(c => c == 'W').ToArray();

    [Theory]
    [InlineData(35, "WWW", new[] { 11, 12, 12 })]
    [InlineData(2, "WL", new[] { 21, -19 })]
    [InlineData(0, "WL", new[] { 20, -20 })]
    [InlineData(-37, "LL", new[] { -19, -18 })]
    [InlineData(21, "WLW", new[] { 20, -20, 21 })]
    [InlineData(64, "WW", new[] { 32, 32 })]
    [InlineData(-64, "LL", new[] { -32, -32 })]
    [InlineData(16, "WW", new[] { 8, 8 })]
    public void Shares_add_up_exactly_with_the_remainder_on_the_latest_games(int total, string results, int[] expected)
    {
        var shares = LpEstimator.Estimate(total, Results(results))!;

        Assert.Equal(expected, shares);
        Assert.Equal(total, shares.Sum());
    }

    [Theory]
    [InlineData(65, "WW")]
    [InlineData(15, "WW")]
    [InlineData(-65, "LL")]
    [InlineData(400, "WLW")]
    [InlineData(int.MinValue, "WL")]
    [InlineData(10, "")]
    public void Implausible_totals_give_no_estimate(int total, string results) =>
        Assert.Null(LpEstimator.Estimate(total, Results(results)));

    [Fact]
    public void Every_possible_estimate_is_exact_and_plausible()
    {
        foreach (var results in new[] { "WL", "WWL", "LLLW", "WWWWWWW" })
        {
            for (var total = -300; total <= 300; total++)
            {
                if (LpEstimator.Estimate(total, Results(results)) is not { } shares)
                    continue;
                Assert.Equal(total, shares.Sum());
                Assert.All(shares.Zip(Results(results)), x =>
                    Assert.InRange(x.Second ? x.First : -x.First, 8, 32));
            }
        }
    }

    [Theory]
    [InlineData("GOLD", "II", "GOLD", "I", RankChange.Promotion)]
    [InlineData("GOLD", "I", "PLATINUM", "IV", RankChange.Promotion)]
    [InlineData("PLATINUM", "IV", "GOLD", "I", RankChange.Demotion)]
    [InlineData("MASTER", "I", "GRANDMASTER", "I", RankChange.Promotion)]
    [InlineData("MASTER", "I", "DIAMOND", "I", RankChange.Demotion)]
    [InlineData("GOLD", "II", "GOLD", "II", RankChange.None)]
    [InlineData(null, null, "GOLD", "II", RankChange.None)]
    public void Rank_changes(string? fromTier, string? fromDivision, string? toTier, string? toDivision, RankChange expected) =>
        Assert.Equal(expected, RankMath.Change(new(fromTier, fromDivision, 10, 1, 1), new(toTier, toDivision, 10, 2, 1)));
}

public sealed class LpSyncTests : IDisposable
{
    private readonly World _w = new();

    public void Dispose() => _w.Dispose();

    private BannerModel Banner(int card) => _w.Publisher.Sent[card].Card.Banner!;
    private string Content(int card) => _w.Publisher.Sent[card].Card.Content;

    private async Task Ready(string tier = "GOLD", string division = "II", int lp = 50)
    {
        _w.Options.InitialMatchCount = 0;
        _w.Riot.Rank("puuid-0", tier, division, lp, 10, 10);
        await _w.Register();
        await _w.Channels(ChannelA);
        _w.Advance(120);
    }

    private void Loss(long number, int minutesAgo) =>
        _w.Play(number, minutesAgo).Info.Participants[0].Win = false;

    [Fact]
    public async Task One_game_gives_an_exact_delta()
    {
        await Ready();
        _w.Play(1);
        _w.Riot.Rank("puuid-0", "GOLD", "II", 71, 11, 10);

        await _w.Run();

        Assert.Equal(new BannerLp("+21", 1, false, null), Banner(0).Lp);
        Assert.Equal("GOLD II", Banner(0).Rank!.Name);
        Assert.Null(Banner(0).Rank!.Change);
        Assert.StartsWith("**VICTORY** · **+21 LP** · Aatrox vs Darius", Content(0));
    }

    [Fact]
    public async Task Several_games_are_estimated_and_only_the_latest_shows_the_rank()
    {
        await Ready();
        _w.Play(1, minutesAgo: 60);
        Loss(2, 30);
        _w.Riot.Rank("puuid-0", "GOLD", "II", 52, 11, 11);

        await _w.Run();

        Assert.Equal(new BannerLp("+21", 1, true, null), Banner(0).Lp);
        Assert.Null(Banner(0).Rank);
        Assert.Equal(new BannerLp("−19", -1, true, null), Banner(1).Lp);
        Assert.Equal("52 LP", Banner(1).Rank!.LpText);
        Assert.Contains("**≈ -19 LP**", Content(1));
    }

    [Theory]
    // Riot compte trois parties, on n'en lit que deux.
    [InlineData(95, 13, 10, "+45")]
    // Deux parties comptées et lues, mais un total impossible à répartir (dodge, decay).
    [InlineData(5, 11, 11, "−45")]
    public async Task Otherwise_only_the_latest_shows_the_grouped_total(int lp, int wins, int losses, string total)
    {
        await Ready();
        _w.Play(1, minutesAgo: 60);
        Loss(2, 30);
        _w.Riot.Rank("puuid-0", "GOLD", "II", lp, wins, losses);

        await _w.Run();

        var games = wins + losses - 20;
        Assert.Null(Banner(0).Lp);
        Assert.Null(Banner(0).Rank);
        Assert.Equal(new BannerLp(total, Math.Sign(lp - 50), false, games), Banner(1).Lp);
        Assert.Contains($"LP · {games} parties**", Content(1));
        Assert.DoesNotContain("LP", Content(0));
    }

    [Fact]
    public async Task Games_from_before_registration_say_nothing_about_LP()
    {
        _w.Play(1, minutesAgo: 500);
        _w.Riot.Rank("puuid-0", "GOLD", "II", 50, 10, 10);
        await _w.Register();
        await _w.Channels(ChannelA);

        await _w.Run();

        Assert.Null(Banner(0).Lp);
        var card = _w.Publisher.Sent[0].Card;
        Assert.DoesNotContain("LP", card.Content);
        Assert.DoesNotContain("non disponible", string.Join(' ', card.Fields.Select(f => f.Value)));
    }

    [Theory]
    [InlineData("GOLD", "I", 12, 11, 10, "PROMOTION")]
    [InlineData("GOLD", "III", 80, 10, 11, "RELÉGATION")]
    public async Task Division_changes_are_labelled(string tier, string division, int lp, int wins, int losses, string label)
    {
        await Ready();
        _w.Play(1);
        _w.Riot.Rank("puuid-0", tier, division, lp, wins, losses);

        await _w.Run();

        Assert.Equal(label, Banner(0).Rank!.Change);
    }

    [Fact]
    public async Task A_remake_between_two_games_takes_no_part_in_the_estimate()
    {
        await Ready();
        _w.Play(1, minutesAgo: 90);
        _w.Play(2, minutesAgo: 60, remake: true);
        _w.Play(3, minutesAgo: 30);
        _w.Riot.Rank("puuid-0", "GOLD", "II", 90, 12, 10);

        await _w.Run();

        Assert.Equal("+20", Banner(0).Lp!.Text);
        Assert.Null(Banner(1).Lp);
        Assert.Null(Banner(1).Badge);
        Assert.Equal("+20", Banner(2).Lp!.Text);
    }
}
