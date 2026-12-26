using System.Collections.Concurrent;
using System.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using RankedTracker.Configuration;
using RankedTracker.Models;
using RankedTracker.Services;
using RankedTracker.Services.Rendering;
using SkiaSharp;

namespace RankedTracker.Tests;

internal sealed class FakeWeb : HttpMessageHandler, IHttpClientFactory
{
    public ConcurrentQueue<string> Requests { get; } = new();
    public Func<string, HttpResponseMessage> Respond { get; set; } = _ => new HttpResponseMessage(HttpStatusCode.NotFound);

    public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var url = request.RequestUri!.ToString();
        Requests.Enqueue(url);
        return Task.FromResult(Respond(url));
    }

    public static HttpResponseMessage Bytes(byte[] bytes) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };

    public static byte[] Png(int width = 8, int height = 8)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.Orange);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}

public sealed class ImageCacheTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("rt-cache-");
    private readonly FakeWeb _http = new() { Respond = _ => FakeWeb.Bytes(FakeWeb.Png()) };

    public void Dispose() => _directory.Delete(recursive: true);

    private GameImageAssets Assets() => new(_http, Path.Combine(_directory.FullName, "cache"), NullLogger<GameImageAssets>.Instance);

    [Fact]
    public async Task An_image_is_downloaded_once_then_served_from_memory_and_disk()
    {
        using var first = Assets();
        var bytes = await first.GetAsync("https://example.test/a.png");
        Assert.Equal(bytes, await first.GetAsync("https://example.test/a.png"));

        using var afterRestart = Assets();
        Assert.Equal(bytes, await afterRestart.GetAsync("https://example.test/a.png"));

        Assert.Single(_http.Requests);
        var file = Assert.Single(Directory.GetFiles(Path.Combine(_directory.FullName, "cache")));
        Assert.DoesNotContain(".tmp", file);
    }

    [Fact]
    public async Task Failures_give_null_and_are_not_cached()
    {
        using var assets = Assets();
        _http.Respond = _ => throw new HttpRequestException("réseau coupé");
        Assert.Null(await assets.GetAsync("https://example.test/a.png"));
        _http.Respond = _ => new HttpResponseMessage(HttpStatusCode.NotFound);
        Assert.Null(await assets.GetAsync("https://example.test/a.png"));
        _http.Respond = _ => FakeWeb.Bytes("<html>portail captif</html>"u8.ToArray());
        Assert.Null(await assets.GetAsync("https://example.test/a.png"));
        _http.Respond = _ => throw new TaskCanceledException("délai dépassé");
        Assert.Null(await assets.GetAsync("https://example.test/a.png"));

        _http.Respond = _ => FakeWeb.Bytes(FakeWeb.Png());
        Assert.NotNull(await assets.GetAsync("https://example.test/a.png"));
    }

    [Fact]
    public async Task An_unusable_cache_directory_does_not_lose_the_image()
    {
        var blocker = Path.Combine(_directory.FullName, "cache");
        await File.WriteAllTextAsync(blocker, "un fichier là où on attend un dossier");
        using var assets = Assets();

        Assert.NotNull(await assets.GetAsync("https://example.test/a.png"));
    }

    [Fact]
    public async Task Cancellation_is_not_mistaken_for_a_missing_image()
    {
        using var assets = Assets();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => assets.GetAsync("https://example.test/a.png", new CancellationToken(true)));
    }
}

public sealed class RenderingTests
{
    private sealed class Assets(Func<string, CancellationToken, Task<byte[]?>> get) : IImageAssets
    {
        public ConcurrentQueue<string> Requested { get; } = new();

        public Task<byte[]?> GetAsync(string url, CancellationToken ct = default)
        {
            Requested.Enqueue(url);
            return get(url, ct);
        }
    }

    private static Assets All() => new((url, _) => Task.FromResult<byte[]?>(
        url.Contains("emblem") ? FakeWeb.Png(400, 200) : FakeWeb.Png(64, 64)));

    private static MatchImageRenderer Renderer(IImageAssets assets, TrackingOptions? options = null, TimeProvider? time = null) =>
        new(assets, Options.Create(options ?? new TrackingOptions()), time ?? TimeProvider.System,
            NullLogger<MatchImageRenderer>.Instance);

    private static BannerModel Model(MatchDto? match = null, CardRank? rank = null, int player = 0)
    {
        match ??= Matches.Fixture();
        return MatchCardFactory.Create(new CardRequest
        {
            Match = match,
            Player = match.Info.Participants[player],
            Rank = rank ?? new CardRank(new RankSnapshot("PLATINUM", "II", 98, 1, 1), 21),
            Region = RiotRegion.EUW,
            GameName = "Joueur",
            TagLine = "EUW",
            MatchPageUrlTemplate = TrackingOptions.DefaultMatchPageUrlTemplate
        }, new FakeDataDragon(), new EmojiMapper()).Banner!;
    }

    private static void AssertPng(byte[]? png, int width, int height)
    {
        Assert.NotNull(png);
        Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], png[..4]);
        using var bitmap = SKBitmap.Decode(png);
        Assert.Equal((width, height), (bitmap.Width, bitmap.Height));
        // Coins arrondis transparents, centre opaque.
        Assert.Equal(0, bitmap.GetPixel(0, 0).Alpha);
        Assert.Equal(255, bitmap.GetPixel(width / 2, height / 2).Alpha);
    }

    private static readonly CardRank Plat = new(new RankSnapshot("PLATINUM", "II", 98, 1, 1));

    public static TheoryData<string, CardRank> Ranks => new()
    {
        { "victoire", Plat with { Delta = 21 } },
        { "défaite", Plat with { Delta = -18 } },
        { "estimation", Plat with { Delta = -24, Estimated = true } },
        { "estimation sans rang", new CardRank(null, 19, Estimated: true) },
        { "groupé", Plat with { Delta = 35, Games = 3 } },
        { "promotion", Plat with { Delta = 22, Change = RankChange.Promotion } },
        { "sans delta", Plat },
        { "ni delta ni rang", CardRank.CatchUp },
        { "grandmaster", new CardRank(new RankSnapshot("GRANDMASTER", "I", 1432, 1, 1), -124, 4) },
        { "non classé", new CardRank(RankSnapshot.Unranked) }
    };

    [Theory]
    [MemberData(nameof(Ranks))]
    public async Task Every_rank_situation_renders(string label, CardRank rank)
    {
        Assert.NotEmpty(label);
        AssertPng(await Renderer(All()).RenderBannerAsync(Model(rank: rank)), 1100, 300);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(7)]
    public async Task Tank_ace_and_defeat_render(int player) =>
        AssertPng(await Renderer(All()).RenderBannerAsync(Model(player: player)), 1100, 300);

    [Fact]
    public async Task Remake_long_names_no_items_and_no_icons_at_all_render()
    {
        var match = Matches.At(1, DateTime.UnixEpoch.AddYears(56), remake: true);
        var me = match.Info.Participants[0];
        me.ChampionName = "Un nom de champion absolument interminable 페이커 😀";
        (me.Item0, me.Item1, me.Item2, me.Item3, me.Item4, me.Item5, me.Item6) = (0, 0, 0, 0, 0, 0, 0);
        var nothing = new Assets((_, _) => Task.FromResult<byte[]?>(null));

        var model = Model(match, Plat);

        Assert.All(model.Items, Assert.Null);
        AssertPng(await Renderer(nothing).RenderBannerAsync(model), 1100, 300);
        AssertPng(await Renderer(nothing).RenderBannerAsync(Model(match, CardRank.CatchUp)), 1100, 300);
    }

    [Fact]
    public async Task Broken_images_and_throwing_sources_become_placeholders()
    {
        var broken = new Assets((url, _) => url.Contains("item")
            ? throw new InvalidOperationException("panne")
            : Task.FromResult<byte[]?>([0x89, 0x50, 0x4E, 0x47, 1, 2, 3]));

        AssertPng(await Renderer(broken).RenderBannerAsync(Model()), 1100, 300);
    }

    [Fact]
    public async Task The_second_splash_is_tried_when_the_first_is_missing()
    {
        var assets = new Assets((url, _) => Task.FromResult(url.Contains("/centered/") ? null : FakeWeb.Png()));

        await Renderer(assets).RenderBannerAsync(Model());

        Assert.Contains(assets.Requested, u => u.Contains("/splash/"));
    }

    [Fact]
    public async Task A_hanging_network_does_not_hold_the_image_back()
    {
        var time = new FakeTimeProvider();
        var requested = new TaskCompletionSource();
        var hanging = new Assets((_, _) =>
        {
            requested.TrySetResult();
            return new TaskCompletionSource<byte[]?>().Task;
        });

        var rendering = Renderer(hanging, time: time).RenderBannerAsync(Model());
        await requested.Task;
        // Le budget de téléchargement (7 s) passe avant le délai de rendu (10 s).
        time.Advance(TimeSpan.FromSeconds(8));

        AssertPng(await rendering.WaitAsync(TimeSpan.FromSeconds(30)), 1100, 300);
    }

    [Fact]
    public async Task Disabled_banners_render_nothing_and_download_nothing()
    {
        var assets = All();

        Assert.Null(await Renderer(assets, new TrackingOptions { BannerEnabled = false }).RenderBannerAsync(Model()));
        Assert.Empty(assets.Requested);
    }

    [Fact]
    public async Task Scoreboard_renders_both_teams_with_any_names()
    {
        var match = Matches.Fixture();
        match.Info.Participants[2].RiotIdGameName = "페이커";
        match.Info.Participants[3].RiotIdGameName = new string('W', 60);
        var model = ScoreboardBuilder.Model(match, new FakeDataDragon());

        Assert.Equal(2, model.Teams.Count);
        Assert.All(model.Teams, t => Assert.Equal(5, t.Rows.Count));
        Assert.All(model.Teams.SelectMany(t => t.Rows), r => Assert.Equal(7, r.Items.Count));
        Assert.Single(model.Teams.SelectMany(t => t.Rows), r => r.Badge!.Kind == BadgeKind.Mvp);
        var png = await Renderer(All()).RenderScoreboardAsync(model);
        using var bitmap = SKBitmap.Decode(png);
        Assert.Equal(1100, bitmap.Width);
        Assert.InRange(bitmap.Height, 750, 850);
    }

    [Fact]
    public void Banner_model_and_message_texts_from_the_fixture()
    {
        var match = Matches.Fixture();
        var card = MatchCardFactory.Create(new CardRequest
        {
            Match = match,
            Player = match.Info.Participants[0],
            Rank = new CardRank(new RankSnapshot("PLATINUM", "II", 98, 1, 1), 21),
            Region = RiotRegion.EUW,
            GameName = "Un Joueur",
            TagLine = "EUW",
            DiscordUserId = 42,
            MatchPageUrlTemplate = TrackingOptions.DefaultMatchPageUrlTemplate
        }, new FakeDataDragon(), new EmojiMapper());
        var banner = card.Banner!;

        Assert.Equal("match-7000000001.png", card.FileName);
        Assert.Equal("https://dpm.lol/Un%20Joueur-EUW?match=7000000001", card.MatchPageUrl);
        Assert.Equal("**VICTORY** · **+21 LP** · Aatrox vs Darius · <@42>", card.Content);
        foreach (var part in new[] { "VICTORY", "Aatrox", "5/2/10", "PLATINUM II 98 LP", "+21 LP", "Item 3078" })
            Assert.Contains(part, card.AltText);
        Assert.True(card.AltText.Length <= 1024);
        Assert.Equal(("25:39", "Solo/Duo", "Top", "Darius"), (banner.Duration, banner.Queue, banner.Role, banner.OpponentName));
        Assert.Equal(("7.4", "63%", "DMG", "23.4k"),
            (banner.CsPerMinute, banner.KillParticipation, banner.DamageLabel, banner.DamageValue));
        Assert.Equal(6, banner.Items.Count);
        Assert.Null(banner.Items[3]);
        Assert.NotNull(banner.Trinket);
        Assert.Equal(0.98, banner.Rank!.Progress!.Value, 3);
        Assert.EndsWith("/emblem-platinum.png", banner.Rank.EmblemUrl);
    }
}

public sealed class DataDragonImageTests
{
    private static HttpResponseMessage Json(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text) };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Icon_urls_follow_the_loaded_version_even_without_spells(bool spells)
    {
        var http = new FakeWeb
        {
            Respond = url => url.Split('/')[^1] switch
            {
                "versions.json" => Json("""["15.1.1"]"""),
                "champion.json" => Json("""{"data":{"MonkeyKing":{"key":"62","name":"Wukong","image":{"full":"MonkeyKing.png"}}}}"""),
                "item.json" => Json("""{"data":{}}"""),
                "runesReforged.json" => Json("""[{"id":8000,"name":"Précision","icon":"perk-images/Styles/7201.png","slots":[{"runes":[{"id":8010,"name":"Conquérant","icon":"perk-images/c.png"}]}]}]"""),
                "summoner.json" when spells => Json("""{"data":{"SummonerFlash":{"key":"4","image":{"full":"SummonerFlash.png"}}}}"""),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound)
            }
        };
        var service = new DataDragonService(http, Options.Create(new TrackingOptions()), NullLogger<DataDragonService>.Instance);
        const string root = "https://ddragon.leagueoflegends.com/cdn";

        await service.RefreshAsync();

        Assert.Equal("Wukong", service.ChampionName(62, "?"));
        Assert.Equal($"{root}/15.1.1/img/item/3078.png", service.ItemIconUrl(3078));
        Assert.Equal($"{root}/img/perk-images/c.png", service.RuneIconUrl(8010));
        Assert.Equal($"{root}/img/perk-images/Styles/7201.png", service.StyleIconUrl(8000));
        Assert.Equal(spells ? $"{root}/15.1.1/img/spell/SummonerFlash.png" : null, service.SpellIconUrl(4));
        Assert.Equal([$"{root}/img/champion/centered/MonkeyKing_0.jpg", $"{root}/img/champion/splash/MonkeyKing_0.jpg"],
            service.ChampionSplashUrls(62));
        Assert.Empty(service.ChampionSplashUrls(999));
    }
}
