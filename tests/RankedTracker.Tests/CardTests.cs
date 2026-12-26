using System.Globalization;
using Discord;
using RankedTracker.Models;
using RankedTracker.Services;

namespace RankedTracker.Tests;

public sealed class CardTests
{
    private static MatchCard Card(MatchDto match, int player = 0, CardRank? rank = null, ulong? user = null, string name = "Shirro0") =>
        MatchCardFactory.Create(new CardRequest
        {
            Match = match,
            Player = match.Info.Participants[player],
            Rank = rank ?? new CardRank(new RankSnapshot("DIAMOND", "III", 36, 11, 10), -2),
            Region = RiotRegion.EUW,
            GameName = name,
            TagLine = "EUW",
            DiscordUserId = user,
            MatchPageUrlTemplate = "https://www.leagueofgraphs.com/match/{region}/{gameId}"
        }, new FakeDataDragon(), new EmojiMapper());

    private static string Field(MatchCard card, string name) => card.Fields.Single(f => f.Name == name).Value;

    [Fact]
    public void Fixture_card_field_by_field_is_culture_invariant()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("fr-FR");
        try
        {
            var card = Card(Matches.Fixture(), user: 42);

            Assert.Equal("25m 39s • Ranked Solo Duo", card.Title);
            Assert.Equal(0x5383E8u, card.Color);
            Assert.Equal("**VICTORY** as **Aatrox** (Top) vs **Darius**\n<@42>\n" +
                         "Item 3078 · Item 3047 · Item 3071 · Item 6333 · Item 3053 · Item 3364", card.Description);
            Assert.Equal("Shirro0#EUW", card.PlayerName);
            Assert.EndsWith("/266.png", card.ThumbnailUrl);
            Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1767000000000), card.Timestamp);
            Assert.Equal("**5/2/10**\n7.50 KDA", Field(card, "KDA"));
            Assert.Equal("7.4 CS/min\n62.5% kill participation", Field(card, "Farm & KP"));
            Assert.Equal("23.4k DMG\n🟦🟦🟦⬛⬛", Field(card, "Damage"));
            Assert.Equal("💎 DIAMOND III\n36 LP (-2)", Field(card, "Rank"));
            // Score calculé à la main avec la formule de la conception : 89,8.
            Assert.EndsWith("Score 90/100", Field(card, "Performance"));
            Assert.Equal("Rune 8010\nArbre 8400", Field(card, "Runes"));
            // Six champs en ligne : deux rangées au plus.
            Assert.Equal(["KDA", "Farm & KP", "Damage", "Rank", "Performance", "Runes"], card.Fields.Select(f => f.Name));
            Assert.All(card.Fields, f => Assert.True(f.Inline));
            Assert.Equal("https://www.leagueofgraphs.com/match/euw/7000000001", card.MatchPageUrl);
            Assert.NotEmpty(card.Footer);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Match_page_uses_the_region_of_the_match_not_of_the_account()
    {
        var match = Matches.Fixture();
        match.Metadata.MatchId = "NA1_123";
        Assert.Equal("https://www.leagueofgraphs.com/match/na/123", Card(match).MatchPageUrl);

        match.Metadata.MatchId = "XX9_123";
        Assert.Equal("https://www.leagueofgraphs.com/match/euw/123", Card(match).MatchPageUrl);
    }

    [Fact]
    public void Tank_is_shown_for_the_team_frontline()
    {
        Assert.Equal("41.0k TANK\n🟦🟦🟦🟦⬛", Field(Card(Matches.Fixture(), player: 1), "Damage"));
        Assert.Equal("50.0k TANK\n🟥🟥🟥🟥🟥", Field(Card(Matches.Fixture(), player: 5), "Damage"));
    }

    [Fact]
    public void Defeat_is_red()
    {
        var card = Card(Matches.Fixture(), player: 7);
        Assert.Equal(0xE84057u, card.Color);
        Assert.StartsWith("**DEFEAT** as **Zed** (Mid) vs **Ahri**", card.Description);
    }

    [Fact]
    public void Perfect_kda_and_team_without_kill()
    {
        var match = Matches.Fixture();
        match.Info.Participants[0].Deaths = 0;
        Assert.Equal("**5/0/10**\nPerfect KDA", Field(Card(match), "KDA"));

        foreach (var p in match.Info.Participants.Where(p => p.TeamId == 100))
            p.Kills = 0;
        Assert.EndsWith("0.0% kill participation", Field(Card(match), "Farm & KP"));
    }

    [Fact]
    public void Remake_has_no_delta_and_no_badge()
    {
        var match = Matches.At(1, DateTime.UnixEpoch.AddYears(56), remake: true);
        var card = Card(match);

        Assert.Equal(MatchCardFactory.RemakeColor, card.Color);
        Assert.StartsWith("**REMAKE**", card.Description);
        Assert.EndsWith("36 LP", Field(card, "Rank"));
        Assert.DoesNotContain(card.Fields, f => f.Name == "Performance");
    }

    [Theory]
    [InlineData("MASTER", "I", "🔮 MASTER\n120 LP (+18)")]
    [InlineData("CHALLENGER", "I", "🏆 CHALLENGER\n120 LP (+18)")]
    public void Apex_tiers_have_no_division(string tier, string division, string expected) =>
        Assert.Equal(expected, Field(Card(Matches.Fixture(), rank: new CardRank(new RankSnapshot(tier, division, 120, 1, 1), 18)), "Rank"));

    [Fact]
    public void Unranked_catch_up_and_no_role()
    {
        Assert.EndsWith("UNRANKED", Field(Card(Matches.Fixture(), rank: new CardRank(RankSnapshot.Unranked)), "Rank"));
        Assert.DoesNotContain(Card(Matches.Fixture(), rank: CardRank.CatchUp).Fields, f => f.Name == "Rank");

        var match = Matches.Fixture();
        match.Info.Participants[0].TeamPosition = "";
        Assert.StartsWith("**VICTORY** as **Aatrox**\n", Card(match).Description);
    }

    [Fact]
    public void Markdown_in_names_is_escaped()
    {
        var match = Matches.Fixture();
        match.Info.Participants[0].ChampionName = "A*_b";
        Assert.Contains(@"**A\*\_b**", Card(match).Description);
    }

    [Fact]
    public void Embed_respects_discord_limits_even_with_huge_values()
    {
        var card = Card(Matches.Fixture()) with
        {
            Title = new string('t', 500),
            Description = new string('d', 4096),
            Footer = new string('f', 3000),
            Fields = Enumerable.Range(0, 30).Select(i => new CardField($"n{i}", new string('v', 2000))).ToList()
        };

        var embed = MatchEmbedBuilder.BuildEmbed(card, includeAuthor: true);

        Assert.Equal(256, embed.Title.Length);
        Assert.True(embed.Length <= 6000);
        Assert.True(embed.Fields.Length <= 25);
        Assert.All(embed.Fields, f => Assert.True(f.Value.Length <= 1024));
    }

    [Fact]
    public void Buttons_are_a_link_and_the_scoreboard()
    {
        var buttons = MatchEmbedBuilder.BuildComponents(Card(Matches.Fixture())).Components
            .OfType<ActionRowComponent>().SelectMany(r => r.Components).OfType<ButtonComponent>().ToList();

        Assert.Equal(["Match Page", "Scoreboard"], buttons.Select(b => b.Label));
        Assert.Equal(ButtonStyle.Link, buttons[0].Style);
        Assert.Equal("scoreboard:EUW1_7000000001", buttons[1].CustomId);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Exactly_one_mvp_among_winners_and_one_ace_among_losers(int seed)
    {
        var random = new Random(seed);
        var match = Matches.Fixture();
        foreach (var p in match.Info.Participants)
            (p.Kills, p.Deaths, p.Assists, p.TotalDamageDealtToChampions) =
                (random.Next(20), random.Next(12), random.Next(20), random.Next(50000));

        var results = PerformanceScorer.Rank(match);

        Assert.True(results.Single(r => r.Value.Badge == PerformanceBadge.Mvp).Key.Win);
        Assert.False(results.Single(r => r.Value.Badge == PerformanceBadge.Ace).Key.Win);
        Assert.Equal(Enumerable.Range(1, 10), results.Values.Select(r => r.Position).Order());
        Assert.All(results.Values, r => Assert.InRange(r.DisplayScore, 0, 100));
        Assert.Equal(results.Values.OrderBy(r => r.Position).Select(r => r.Score), results.Values.Select(r => r.Score).OrderDescending());
    }

    [Fact]
    public void Flavor_text_is_deterministic_and_every_category_has_phrases()
    {
        Assert.All(Enum.GetValues<FlavorCategory>(), c =>
        {
            Assert.True(FlavorTextProvider.PhrasesFor(c).Count >= 3);
            Assert.All(FlavorTextProvider.PhrasesFor(c), p => Assert.False(string.IsNullOrWhiteSpace(p)));
        });
        Assert.Equal(Card(Matches.Fixture()).Footer, Card(Matches.Fixture()).Footer);
        // FNV-1a : valeurs de référence publiées.
        Assert.Equal(0xE40C292Cu, TextUtils.StableHash("a"));
        var footers = Enumerable.Range(0, 30).Select(i => Card(Matches.At(i, DateTime.UnixEpoch.AddYears(56))).Footer);
        Assert.True(footers.Distinct().Count() > 1);
    }

    [Theory]
    [InlineData(FlavorCategory.Pentakill)]
    [InlineData(FlavorCategory.PerfectWin)]
    [InlineData(FlavorCategory.GreatKdaLoss)]
    [InlineData(FlavorCategory.CarriedWin)]
    [InlineData(FlavorCategory.RoughLoss)]
    [InlineData(FlavorCategory.ShortGame)]
    [InlineData(FlavorCategory.LongGame)]
    public void Each_situation_picks_its_category(FlavorCategory expected)
    {
        var match = Matches.Fixture();
        var p = match.Info.Participants[0];
        switch (expected)
        {
            case FlavorCategory.Pentakill: p.PentaKills = 1; break;
            case FlavorCategory.PerfectWin: p.Deaths = 0; break;
            case FlavorCategory.GreatKdaLoss: p.Win = false; break;
            case FlavorCategory.CarriedWin: (p.Kills, p.Deaths, p.Assists) = (1, 10, 2); break;
            case FlavorCategory.RoughLoss: (p.Kills, p.Deaths, p.Assists, p.Win) = (1, 10, 2, false); break;
            case FlavorCategory.ShortGame: match.Info.GameDuration = 1000; break;
            case FlavorCategory.LongGame: match.Info.GameDuration = 2700; break;
        }

        Assert.Equal(expected, FlavorTextProvider.Categorize(match, p, PerformanceBadge.None));
    }

    [Fact]
    public void Scoreboard_lists_ten_players_and_survives_backticks()
    {
        var text = ScoreboardBuilder.Build(Matches.Fixture(), new FakeDataDragon()).Description;

        Assert.Equal(4, text.Split("```").Length - 1);
        Assert.DoesNotContain('`', text.Replace("```", ""));
        Assert.Contains("Mid'Guy", text);
        foreach (var champion in Matches.Fixture().Info.Participants.Select(p => p.ChampionName))
            Assert.Contains(champion, text);
        Assert.Contains("VICTORY — 24 kills", text);
        Assert.Contains("DEFEAT — 16 kills", text);
        Assert.Contains("5/2/10", text);
        Assert.Contains("23.4k 190", text);
    }
}
