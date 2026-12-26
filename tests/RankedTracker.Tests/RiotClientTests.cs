using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using RankedTracker.Configuration;
using RankedTracker.Models;
using RankedTracker.Services;

namespace RankedTracker.Tests;

/// <summary>Horloge de test qui signale chaque attente demandée, pour l'avancer exactement d'autant.</summary>
public sealed class DelayTime : FakeTimeProvider
{
    private static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(15);
    private readonly Channel<TimeSpan> _pending = Channel.CreateUnbounded<TimeSpan>();

    public List<double> Delays { get; } = [];

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = base.CreateTimer(callback, state, dueTime, period);
        if (dueTime > TimeSpan.Zero && dueTime != AttemptTimeout)
            _pending.Writer.TryWrite(dueTime);
        return timer;
    }

    public async Task<T> Run<T>(Task<T> task)
    {
        while (!task.IsCompleted)
        {
            var next = _pending.Reader.WaitToReadAsync().AsTask();
            await Task.WhenAny(task, next).WaitAsync(TimeSpan.FromSeconds(20));
            while (!task.IsCompleted && _pending.Reader.TryRead(out var delay))
            {
                Delays.Add(delay.TotalSeconds);
                Advance(delay);
            }
        }
        return await task;
    }
}

public sealed class FakeHttp(DelayTime time) : HttpMessageHandler
{
    public ConcurrentQueue<(Uri Url, string? Token, DateTimeOffset At)> Calls { get; } = new();
    public Func<int, HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> Respond { get; set; } =
        (_, _, _) => Task.FromResult(Json("{}"));

    public static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    public void Always(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        Respond = (_, _, _) => Task.FromResult(Json(body, status));

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var token = request.Headers.TryGetValues("X-Riot-Token", out var values) ? values.Single() : null;
        Calls.Enqueue((request.RequestUri!, token, time.GetUtcNow()));
        return Respond(Calls.Count, request, ct);
    }
}

public sealed class RiotClientTests : IDisposable
{
    private const string Key = "RGAPI-test-secret";

    private readonly DelayTime _time = new();
    private readonly FakeHttp _http;
    private readonly ServiceProvider _services;
    private readonly AllLogs _logs = new();
    private readonly RiotOptions _options = new();

    public RiotClientTests()
    {
        _http = new FakeHttp(_time);
        var services = new ServiceCollection();
        services.AddLogging(b => b.SetMinimumLevel(LogLevel.Information).AddProvider(_logs)
            .AddFilter("System.Net.Http", LogLevel.Warning));
        services.AddSingleton<TimeProvider>(_time);
        services.AddSingleton(Microsoft.Extensions.Options.Options.Create(_options));
        _options.ApiKey = Key;
        // Le même enregistrement que le bot, réseau remplacé.
        services.AddRiotClient().ConfigurePrimaryHttpMessageHandler(() => _http);
        _services = services.BuildServiceProvider();
    }

    public void Dispose() => _services.Dispose();

    private IRiotApiClient Client => _services.GetRequiredService<IRiotApiClient>();

    private Task<RiotSummoner?> Summoner(IRiotApiClient? client = null, RiotRegion region = RiotRegion.EUW) =>
        (client ?? Client).GetSummonerByPuuidAsync(region, "p");

    private const string Ok = """{"puuid":"p","profileIconId":7}""";

    [Theory]
    [InlineData(RiotRegion.EUW, "euw1", "europe", "europe")]
    [InlineData(RiotRegion.EUNE, "eun1", "europe", "europe")]
    [InlineData(RiotRegion.TR, "tr1", "europe", "europe")]
    [InlineData(RiotRegion.RU, "ru", "europe", "europe")]
    [InlineData(RiotRegion.ME, "me1", "europe", "europe")]
    [InlineData(RiotRegion.NA, "na1", "americas", "americas")]
    [InlineData(RiotRegion.BR, "br1", "americas", "americas")]
    [InlineData(RiotRegion.LAN, "la1", "americas", "americas")]
    [InlineData(RiotRegion.LAS, "la2", "americas", "americas")]
    [InlineData(RiotRegion.KR, "kr", "asia", "asia")]
    [InlineData(RiotRegion.JP, "jp1", "asia", "asia")]
    [InlineData(RiotRegion.OCE, "oc1", "sea", "asia")]
    [InlineData(RiotRegion.SG, "sg2", "sea", "asia")]
    [InlineData(RiotRegion.TW, "tw2", "sea", "asia")]
    [InlineData(RiotRegion.VN, "vn2", "sea", "asia")]
    public async Task Exact_urls_and_hosts(RiotRegion region, string platform, string match, string account)
    {
        _http.Respond = (_, request, _) => Task.FromResult(FakeHttp.Json(
            request.RequestUri!.AbsolutePath.Contains("/entries/") || request.RequestUri.AbsolutePath.EndsWith("/ids") ? "[]" : "{}"));
        var client = Client;

        await client.GetAccountByRiotIdAsync(region, "a", "b");
        await client.GetSummonerByPuuidAsync(region, "p");
        await client.GetLeagueEntriesByPuuidAsync(region, "p");
        await client.GetMatchIdsAsync(region, "p", 100, 100, 1234);
        await client.GetMatchIdsAsync(region, "p", 0, 3, null);
        await client.GetMatchAsync(region, $"{platform.ToUpperInvariant()}_5");

        Assert.Equal(
        [
            $"https://{account}.api.riotgames.com/riot/account/v1/accounts/by-riot-id/a/b",
            $"https://{platform}.api.riotgames.com/lol/summoner/v4/summoners/by-puuid/p",
            $"https://{platform}.api.riotgames.com/lol/league/v4/entries/by-puuid/p",
            $"https://{match}.api.riotgames.com/lol/match/v5/matches/by-puuid/p/ids?type=ranked&start=100&count=100&startTime=1234",
            $"https://{match}.api.riotgames.com/lol/match/v5/matches/by-puuid/p/ids?type=ranked&start=0&count=3",
            $"https://{match}.api.riotgames.com/lol/match/v5/matches/{platform.ToUpperInvariant()}_5"
        ], _http.Calls.Select(c => c.Url.AbsoluteUri));
        Assert.All(_http.Calls, c => Assert.Equal(Key, c.Token));
    }

    [Theory]
    [InlineData("Le Pseudo", "Le%20Pseudo")]
    [InlineData("Éloïse", "%C3%89lo%C3%AFse")]
    [InlineData("페이커", "%ED%8E%98%EC%9D%B4%EC%BB%A4")]
    [InlineData("a/b?c", "a%2Fb%3Fc")]
    public async Task Riot_id_is_escaped(string name, string escaped)
    {
        await Client.GetAccountByRiotIdAsync(RiotRegion.KR, name, "KR1");

        Assert.EndsWith($"/by-riot-id/{escaped}/KR1", _http.Calls.Single().Url.AbsoluteUri);
    }

    [Fact]
    public async Task Not_found_is_null_or_empty()
    {
        _http.Always("{}", HttpStatusCode.NotFound);

        Assert.Null(await Summoner());
        Assert.Null(await Client.GetMatchAsync(RiotRegion.EUW, "EUW1_1"));
        Assert.Empty(await Client.GetLeagueEntriesByPuuidAsync(RiotRegion.EUW, "p"));
        Assert.Empty(await Client.GetMatchIdsAsync(RiotRegion.EUW, "p", 0, 1, null));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task Bad_key(HttpStatusCode status)
    {
        _http.Always("{}", status);

        await Assert.ThrowsAsync<RiotAuthException>(() => Summoner());
        Assert.Single(_http.Calls);
    }

    [Fact]
    public async Task Undecryptable_puuid_and_other_bad_request()
    {
        _http.Always("""{"status":{"message":"Bad Request - Exception decrypting abc","status_code":400}}""", HttpStatusCode.BadRequest);
        await Assert.ThrowsAsync<RiotBadPuuidException>(() => Summoner());

        _http.Always("""{"status":{"message":"Bad Request","status_code":400}}""", HttpStatusCode.BadRequest);
        var error = await Assert.ThrowsAsync<RiotApiException>(() => Summoner());
        Assert.IsType<RiotApiException>(error);
    }

    [Theory]
    [InlineData("seconds", 7)]
    [InlineData("date", 9)]
    [InlineData("none", 5)]
    public async Task Rate_limited_waits_for_Retry_After(string kind, int expected)
    {
        _http.Respond = (call, _, _) =>
        {
            if (call > 1)
                return Task.FromResult(FakeHttp.Json(Ok));
            var response = FakeHttp.Json("{}", HttpStatusCode.TooManyRequests);
            if (kind == "seconds")
                response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(7));
            if (kind == "date")
                response.Headers.RetryAfter = new RetryConditionHeaderValue(_time.GetUtcNow().AddSeconds(9));
            return Task.FromResult(response);
        };

        var summoner = await _time.Run(Summoner());

        Assert.Equal(7, summoner!.ProfileIconId);
        Assert.Equal([(double)expected], _time.Delays);
        var calls = _http.Calls.ToList();
        Assert.Equal(TimeSpan.FromSeconds(expected), calls[1].At - calls[0].At);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task Gives_up_after_MaxRetries(HttpStatusCode status)
    {
        _options.MaxRetries = 2;
        _http.Always("{}", status);

        await Assert.ThrowsAsync<RiotApiException>(() => _time.Run(Summoner()));

        Assert.Equal(3, _http.Calls.Count);
    }

    [Fact]
    public async Task Server_and_network_errors_are_retried_with_exponential_backoff()
    {
        _http.Respond = (call, _, _) => call switch
        {
            1 => Task.FromResult(FakeHttp.Json("{}", HttpStatusCode.BadGateway)),
            2 => throw new HttpRequestException("coupure"),
            3 => Task.FromResult(FakeHttp.Json("{}", HttpStatusCode.ServiceUnavailable)),
            _ => Task.FromResult(FakeHttp.Json(Ok))
        };

        Assert.NotNull(await _time.Run(Summoner()));

        Assert.Equal([1.0, 2.0, 4.0], _time.Delays);
        Assert.DoesNotContain(Key, _logs.All);
    }

    [Fact]
    public async Task A_hanging_attempt_times_out_and_is_retried()
    {
        var hanging = new TaskCompletionSource();
        _http.Respond = async (call, _, ct) =>
        {
            if (call > 1)
                return FakeHttp.Json(Ok);
            hanging.SetResult();
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException();
        };

        var request = Summoner();
        await hanging.Task.WaitAsync(TimeSpan.FromSeconds(10));
        _time.Advance(TimeSpan.FromSeconds(15));

        Assert.NotNull(await _time.Run(request));
        Assert.Equal(2, _http.Calls.Count);
    }

    [Fact]
    public async Task Per_second_limit()
    {
        _options.RequestsPerSecond = 2;
        _http.Always(Ok);
        var client = Client;
        var start = _time.GetUtcNow();

        for (var i = 0; i < 5; i++)
            await _time.Run(Summoner(client));

        Assert.Equal([0, 0, 1, 1, 2], _http.Calls.Select(c => (c.At - start).TotalSeconds));
    }

    [Fact]
    public async Task Two_minute_limit()
    {
        _options.RequestsPerTwoMinutes = 3;
        _http.Always(Ok);
        var start = _time.GetUtcNow();

        for (var i = 0; i < 4; i++)
            await _time.Run(Summoner());

        Assert.Equal([0, 0, 0, 120], _http.Calls.Select(c => (c.At - start).TotalSeconds));
    }

    [Fact]
    public async Task Hosts_have_independent_quotas_and_blocks()
    {
        _options.RequestsPerSecond = 1;
        _options.MaxRetries = 0;
        _http.Respond = (_, request, _) => Task.FromResult(request.RequestUri!.Host.StartsWith("euw1")
            ? FakeHttp.Json("{}", HttpStatusCode.TooManyRequests)
            : FakeHttp.Json(Ok));
        await Assert.ThrowsAsync<RiotApiException>(() => Summoner());

        await Summoner(region: RiotRegion.NA).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Empty(_time.Delays);
        var blocked = Summoner();
        Assert.False(blocked.IsCompleted);
        await Assert.ThrowsAsync<RiotApiException>(() => _time.Run(blocked));
        Assert.Equal([5.0], _time.Delays);
    }

    [Fact]
    public async Task Match_is_read_with_the_real_json_shape_and_cached()
    {
        _http.Always(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "match.json")));

        var match = (await Client.GetMatchAsync(RiotRegion.EUW, "EUW1_7000000001"))!;
        await Client.GetMatchAsync(RiotRegion.EUW, "EUW1_7000000001");

        Assert.Single(_http.Calls);
        Assert.Equal(420, match.Info.QueueId);
        Assert.Equal(TimeSpan.FromSeconds(1539), match.Duration);
        Assert.Equal(10, match.Info.Participants.Count);
        var p = match.Info.Participants[0];
        Assert.Equal(("Shirro0", "EUW", "TOP", 266, 190), (p.RiotIdGameName, p.RiotIdTagline, p.TeamPosition, p.ChampionId, p.CreepScore));
        Assert.Equal([3078, 3047, 3071, 6333, 3053, 3364], p.Items);
        Assert.Equal(8010, p.Perks!.Styles[0].Selections[0].Perk);
        Assert.Equal(8400, p.Perks.Styles[1].Style);
    }

    [Fact]
    public async Task Unreadable_answer_and_unreachable_api_become_RiotApiException()
    {
        _http.Always("<html>");
        await Assert.ThrowsAsync<RiotApiException>(() => Summoner());

        _options.MaxRetries = 0;
        _http.Respond = (_, _, _) => throw new HttpRequestException("dns");
        await Assert.ThrowsAsync<RiotApiException>(() => Summoner());
    }
}

public sealed class AllLogs : ILoggerProvider
{
    private readonly ListLogger<object> _logger = new();
    public string All => _logger.All;
    public ILogger CreateLogger(string categoryName) => _logger;
    public void Dispose() { }
}
