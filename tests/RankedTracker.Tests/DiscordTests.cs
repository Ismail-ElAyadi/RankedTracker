using System.Net;
using System.Text;
using System.Text.Json;
using Discord;
using Discord.Interactions;
using Discord.Net.Rest;
using Discord.Rest;
using Discord.WebSocket;
using Microsoft.Extensions.DependencyInjection;
using RankedTracker.Commands;
using RankedTracker.Models;
using RankedTracker.Services;
using RankedTracker.Services.Rendering;

namespace RankedTracker.Tests;

/// <summary>Discord simulé sous Discord.Net : rien ne sort sur le réseau.</summary>
public sealed class FakeDiscord : IRestClient
{
    public List<(string Method, string Endpoint, string? Json)> Calls { get; } = [];
    /// <summary>Envois multipart : fichiers joints par leur nom.</summary>
    public List<(string Endpoint, string? Json, IReadOnlyList<string> Files)> Uploads { get; } = [];
    public (HttpStatusCode, string)? UploadError { get; set; }
    public Func<string, string, (HttpStatusCode, string)?> Override { get; set; } = (_, _) => null;

    public const string User = """{"id":"900","username":"bot","discriminator":"0000","avatar":null,"bot":true}""";

    public RestClientProvider Provider => _ => this;

    public void SetHeader(string key, string value) { }
    public void SetCancelToken(CancellationToken cancelToken) { }
    public void Dispose() { }

    public Task<RestResponse> SendAsync(string method, string endpoint, CancellationToken cancelToken, bool headerOnly = false,
        string? reason = null, IEnumerable<KeyValuePair<string, IEnumerable<string>>>? requestHeaders = null) =>
        Handle(method, endpoint, null);

    public Task<RestResponse> SendAsync(string method, string endpoint, string json, CancellationToken cancelToken,
        bool headerOnly = false, string? reason = null, IEnumerable<KeyValuePair<string, IEnumerable<string>>>? requestHeaders = null) =>
        Handle(method, endpoint, json);

    public Task<RestResponse> SendAsync(string method, string endpoint, IReadOnlyDictionary<string, object> multipartParams,
        CancellationToken cancelToken, bool headerOnly = false, string? reason = null,
        IEnumerable<KeyValuePair<string, IEnumerable<string>>>? requestHeaders = null)
    {
        var json = multipartParams.TryGetValue("payload_json", out var payload) ? payload.ToString() : null;
        // MultipartFile est interne à Discord.Net : lu par réflexion.
        var files = multipartParams.Values
            .Where(v => v.GetType().Name == "MultipartFile")
            .Select(v => (string)v.GetType().GetProperty("Filename")!.GetValue(v)!)
            .ToList();
        Uploads.Add((endpoint.Split('?')[0], json, files));
        return UploadError is { } error
            ? Task.FromResult(new RestResponse(error.Item1, [], new MemoryStream(Encoding.UTF8.GetBytes(error.Item2))))
            : Handle(method, endpoint, json);
    }

    public static string Message(string channel = "10") =>
        $$"""{"id":"5000","channel_id":"{{channel}}","type":0,"content":"","author":{{User}},"timestamp":"2026-01-01T00:00:00Z","attachments":[],"embeds":[],"mentions":[],"mention_roles":[],"mention_everyone":false,"tts":false,"pinned":false}""";

    public static string Webhook(string id = "777", string token = "secret-webhook-token") =>
        $$"""{"id":"{{id}}","type":1,"channel_id":"10","guild_id":"1","name":"RankedTracker","avatar":null,"token":"{{token}}","application_id":"900"}""";

    private Task<RestResponse> Handle(string method, string endpoint, string? json)
    {
        endpoint = endpoint.Split('?')[0];
        Calls.Add((method, endpoint, json));
        var (status, body) = Override(method, endpoint) ?? Default(method, endpoint);
        return Task.FromResult(new RestResponse(status, [], new MemoryStream(Encoding.UTF8.GetBytes(body))));
    }

    private static (HttpStatusCode, string) Default(string method, string endpoint)
    {
        var parts = endpoint.Split('/');
        return (method, parts[0]) switch
        {
            ("GET", "users") => (HttpStatusCode.OK, User),
            ("GET", "oauth2") => (HttpStatusCode.OK, """{"id":"900","name":"bot","icon":null,"description":"","flags":0,"owner":{"id":"2","username":"o","discriminator":"0000","avatar":null}}"""),
            ("PUT", "applications") => (HttpStatusCode.OK, "[]"),
            ("GET", "channels") when parts.Length == 2 => (HttpStatusCode.OK, $$"""{"id":"{{parts[1]}}","type":0,"guild_id":"1","name":"lol","position":0,"permission_overwrites":[]}"""),
            ("GET", "channels") => (HttpStatusCode.OK, "[]"),
            ("POST", "channels") when parts[^1] == "webhooks" => (HttpStatusCode.OK, Webhook()),
            ("POST", "channels") => (HttpStatusCode.OK, Message(parts[1])),
            ("GET", "webhooks") => (HttpStatusCode.OK, Webhook(parts[1], parts[2])),
            ("POST", "webhooks") => (HttpStatusCode.OK, Message()),
            _ => (HttpStatusCode.NotFound, """{"code":0,"message":"route inconnue"}""")
        };
    }

    public static (HttpStatusCode, string) Error(HttpStatusCode status, int code) =>
        (status, $$"""{"code":{{code}},"message":"erreur"}""");
}

public sealed class PublisherTests : IAsyncLifetime
{
    private readonly FakeDiscord _discord = new();
    private readonly TestDb _db = new();
    private readonly FakeRenderer _renderer = new();
    private readonly ListLogger<DiscordMatchPublisher> _log = new();
    private DiscordSocketClient _client = null!;
    private DiscordMatchPublisher _publisher = null!;

    public async Task InitializeAsync()
    {
        _client = new DiscordSocketClient(new DiscordSocketConfig { RestClientProvider = _discord.Provider });
        await _client.LoginAsync(TokenType.Bot, "faux-jeton", validateToken: false);
        _publisher = new DiscordMatchPublisher(_client, new DiscordRestConfig { RestClientProvider = _discord.Provider },
            _renderer, _db, _log);
    }

    public async Task DisposeAsync()
    {
        _publisher.Dispose();
        await _client.DisposeAsync();
        _db.Dispose();
    }

    private async Task<TrackedChannelRef> Channel(bool withWebhook)
    {
        var channel = new Data.TrackedChannel
        {
            ChannelId = 10, GuildId = 1,
            WebhookId = withWebhook ? 555UL : null, WebhookToken = withWebhook ? "ancien-jeton" : null
        };
        await using var db = _db.CreateDbContext();
        db.Channels.Add(channel);
        await db.SaveChangesAsync();
        return new TrackedChannelRef(channel);
    }

    private sealed record TrackedChannelRef(Data.TrackedChannel Value);

    private static MatchCard Card(string name = "Shirro0#EUW") => new()
    {
        MatchId = "EUW1_1", PlayerName = name, AvatarUrl = "https://example.test/266.png", Title = "25m 39s • Ranked Solo Duo",
        Color = 0x5383E8, Description = "**VICTORY** <@42>", Timestamp = DateTimeOffset.UnixEpoch,
        Fields = [new CardField("KDA", "1/1/1")], Footer = "pied", MatchPageUrl = "https://example.test/match"
    };

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

    private JsonElement Posted(string prefix) =>
        Parse(_discord.Calls.Last(c => c.Method == "POST" && c.Endpoint.StartsWith(prefix)).Json!);

    private static void AssertButtons(JsonElement message)
    {
        var buttons = message.GetProperty("components")[0].GetProperty("components");
        Assert.Equal("https://example.test/match", buttons[0].GetProperty("url").GetString());
        Assert.Equal("scoreboard:EUW1_1", buttons[1].GetProperty("custom_id").GetString());
    }

    // AllowedMentions.None de Discord.Net : aucun type autorisé (parse nul ou vide), aucun membre ni rôle.
    private static void AssertNoPing(JsonElement message)
    {
        var mentions = message.GetProperty("allowed_mentions");
        foreach (var property in mentions.EnumerateObject())
            Assert.True(property.Value.ValueKind == JsonValueKind.Null
                        || property.Value.ValueKind == JsonValueKind.Array && property.Value.GetArrayLength() == 0,
                mentions.ToString());
    }

    private async Task<Data.TrackedChannel> Stored()
    {
        await using var db = _db.CreateDbContext();
        return db.Channels.Single();
    }

    [Fact]
    public async Task Webhook_message_carries_player_name_avatar_embed_buttons_and_no_ping()
    {
        var channel = (await Channel(withWebhook: true)).Value;

        var first = await _publisher.PublishAsync(channel, Card());
        Assert.True(first == PublishResult.Published, _log.All + string.Join("\n", _discord.Calls));
        Assert.Equal(PublishResult.Published, await _publisher.PublishAsync(channel, Card()));

        var message = Posted("webhooks/555/");
        Assert.Equal("Shirro0#EUW", message.GetProperty("username").GetString());
        Assert.Equal("https://example.test/266.png", message.GetProperty("avatar_url").GetString());
        var embed = message.GetProperty("embeds")[0];
        Assert.Equal("25m 39s • Ranked Solo Duo", embed.GetProperty("title").GetString());
        Assert.False(embed.TryGetProperty("author", out var author) && author.ValueKind == JsonValueKind.Object);
        AssertButtons(message);
        AssertNoPing(message);
        // Le client webhook est réutilisé : un seul appel de vérification.
        Assert.Single(_discord.Calls, c => c.Method == "GET" && c.Endpoint.StartsWith("webhooks/"));
    }

    [Theory]
    [InlineData("Discord fan#EUW")]
    [InlineData("xXclydeXx#EUW")]
    public async Task Forbidden_words_are_neutralised_in_the_webhook_name(string name)
    {
        await _publisher.PublishAsync((await Channel(withWebhook: true)).Value, Card(name));

        var sent = Posted("webhooks/").GetProperty("username").GetString()!;
        Assert.DoesNotContain("discord", sent, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("clyde", sent, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(name.Length, sent.Length);
    }

    [Fact]
    public async Task Missing_webhook_is_created_and_saved()
    {
        var channel = (await Channel(withWebhook: false)).Value;

        var created = await _publisher.PublishAsync(channel, Card());
        Assert.True(created == PublishResult.Published, _log.All + string.Join("\n", _discord.Calls));

        Assert.Contains(_discord.Calls, c => c is { Method: "POST", Endpoint: "channels/10/webhooks" });
        Assert.Equal((ulong)777, (await Stored()).WebhookId);
        Assert.Equal("secret-webhook-token", (await Stored()).WebhookToken);
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("POST")]
    public async Task Deleted_webhook_is_recreated_once(string failingMethod)
    {
        var channel = (await Channel(withWebhook: true)).Value;
        _discord.Override = (method, endpoint) => method == failingMethod && endpoint.StartsWith("webhooks/555/")
            ? FakeDiscord.Error(HttpStatusCode.NotFound, 10015) : null;

        var result = await _publisher.PublishAsync(channel, Card());

        Assert.Equal(PublishResult.Published, result);
        Assert.Equal((ulong)777, (await Stored()).WebhookId);
        AssertButtons(Posted("webhooks/777/"));
    }

    [Fact]
    public async Task Without_ManageWebhooks_the_bot_posts_with_an_author()
    {
        var channel = (await Channel(withWebhook: false)).Value;
        _discord.Override = (_, endpoint) => endpoint == "channels/10/webhooks"
            ? FakeDiscord.Error(HttpStatusCode.Forbidden, 50013) : null;

        Assert.Equal(PublishResult.Published, await _publisher.PublishAsync(channel, Card()));

        var message = Posted("channels/10/messages");
        var embed = message.TryGetProperty("embeds", out var embeds) ? embeds[0] : message.GetProperty("embed");
        Assert.Equal("Shirro0#EUW", embed.GetProperty("author").GetProperty("name").GetString());
        Assert.Equal("https://example.test/266.png", embed.GetProperty("author").GetProperty("icon_url").GetString());
        AssertNoPing(message);
        AssertButtons(message);
        Assert.Null((await Stored()).WebhookId);
    }

    [Theory]
    [InlineData(403, 50013, PublishResult.Forbidden)]
    [InlineData(403, 50001, PublishResult.Forbidden)]
    [InlineData(404, 10003, PublishResult.ChannelGone)]
    [InlineData(400, 50035, PublishResult.Rejected)]
    [InlineData(500, 0, PublishResult.TransientFailure)]
    public async Task Discord_errors_are_classified_and_no_secret_is_logged(int status, int code, PublishResult expected)
    {
        var channel = (await Channel(withWebhook: true)).Value;
        _discord.Override = (method, endpoint) => method == "POST" && endpoint.StartsWith("webhooks/")
            ? FakeDiscord.Error((HttpStatusCode)status, code) : null;

        Assert.Equal(expected, await _publisher.PublishAsync(channel, Card()));

        Assert.DoesNotContain("ancien-jeton", _log.All);
        Assert.DoesNotContain("webhooks/", _log.All);
    }

    private static MatchCard ImageCard() => Card() with
    {
        Banner = new BannerModel
        {
            Outcome = BannerOutcome.Victory, Queue = "Solo/Duo", Duration = "25:39", ChampionName = "Aatrox",
            KdaRatio = "7.50 KDA", CsPerMinute = "7.4", KillParticipation = "62%", DamageLabel = "DMG", DamageValue = "23.4k"
        },
        Content = "**VICTORY** · **+21 LP** · Aatrox vs Darius · <@42>",
        AltText = "VICTORY. Aatrox. +21 LP.",
        FileName = "match-1.png"
    };

    private static void AssertImageMessage((string Endpoint, string? Json, IReadOnlyList<string> Files) upload, string content)
    {
        Assert.Equal(["match-1.png"], upload.Files);
        var message = Parse(upload.Json!);
        Assert.Equal(content, message.GetProperty("content").GetString());
        Assert.Equal("VICTORY. Aatrox. +21 LP.",
            message.GetProperty("attachments")[0].GetProperty("description").GetString());
        Assert.True(!message.TryGetProperty("embeds", out var embeds) || embeds.ValueKind != JsonValueKind.Array
                    || embeds.GetArrayLength() == 0);
        AssertButtons(message);
        AssertNoPing(message);
    }

    [Fact]
    public async Task Webhook_sends_the_image_with_alt_text_content_buttons_and_no_embed()
    {
        var channel = (await Channel(withWebhook: true)).Value;

        var result = await _publisher.PublishAsync(channel, ImageCard());

        Assert.True(result == PublishResult.Published, _log.All + string.Join("\n", _discord.Calls));
        var upload = Assert.Single(_discord.Uploads);
        Assert.StartsWith("webhooks/555/", upload.Endpoint);
        AssertImageMessage(upload, "**VICTORY** · **+21 LP** · Aatrox vs Darius · <@42>");
        var message = Parse(upload.Json!);
        Assert.Equal("Shirro0#EUW", message.GetProperty("username").GetString());
        Assert.Equal("https://example.test/266.png", message.GetProperty("avatar_url").GetString());
        Assert.DoesNotContain(_discord.Calls, c => c.Method == "POST" && c.Json!.Contains("\"embeds\":[{"));
    }

    [Fact]
    public async Task Bot_message_prefixes_the_player_name()
    {
        var channel = (await Channel(withWebhook: false)).Value;
        _discord.Override = (_, endpoint) => endpoint == "channels/10/webhooks"
            ? FakeDiscord.Error(HttpStatusCode.Forbidden, 50013) : null;

        Assert.Equal(PublishResult.Published, await _publisher.PublishAsync(channel, ImageCard()));

        var upload = Assert.Single(_discord.Uploads);
        Assert.Equal("channels/10/messages", upload.Endpoint);
        AssertImageMessage(upload, "**Shirro0\\#EUW** · **VICTORY** · **+21 LP** · Aatrox vs Darius · <@42>");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Failed_rendering_falls_back_to_the_embed(bool withWebhook)
    {
        var channel = (await Channel(withWebhook)).Value;
        if (!withWebhook)
            _discord.Override = (_, endpoint) => endpoint == "channels/10/webhooks"
                ? FakeDiscord.Error(HttpStatusCode.Forbidden, 50013) : null;
        _renderer.Result = null;

        Assert.Equal(PublishResult.Published, await _publisher.PublishAsync(channel, ImageCard()));

        Assert.Empty(_discord.Uploads);
        var message = Posted(withWebhook ? "webhooks/555/" : "channels/10/messages");
        var embed = message.TryGetProperty("embeds", out var embeds) ? embeds[0] : message.GetProperty("embed");
        Assert.Equal("25m 39s • Ranked Solo Duo", embed.GetProperty("title").GetString());
        AssertButtons(message);
    }

    [Theory]
    [InlineData(true, 403, 50013)]
    [InlineData(true, 403, 50001)]
    [InlineData(true, 400, 50035)]
    [InlineData(true, 413, 40005)]
    [InlineData(false, 403, 50013)]
    public async Task Refused_file_falls_back_to_the_embed(bool withWebhook, int status, int code)
    {
        var channel = (await Channel(withWebhook)).Value;
        if (!withWebhook)
            _discord.Override = (_, endpoint) => endpoint == "channels/10/webhooks"
                ? FakeDiscord.Error(HttpStatusCode.Forbidden, 50013) : null;
        _discord.UploadError = FakeDiscord.Error((HttpStatusCode)status, code);

        Assert.Equal(PublishResult.Published, await _publisher.PublishAsync(channel, ImageCard()));

        Assert.Single(_discord.Uploads);
        var message = Posted(withWebhook ? "webhooks/555/" : "channels/10/messages");
        Assert.True(message.TryGetProperty("embeds", out _) || message.TryGetProperty("embed", out _));
        Assert.Contains("Joindre des fichiers", _log.All);
        Assert.DoesNotContain("ancien-jeton", _log.All);
    }

    [Fact]
    public async Task Server_error_on_the_upload_is_retried_later_not_downgraded()
    {
        var channel = (await Channel(withWebhook: true)).Value;
        _discord.UploadError = FakeDiscord.Error(HttpStatusCode.InternalServerError, 0);

        Assert.Equal(PublishResult.TransientFailure, await _publisher.PublishAsync(channel, ImageCard()));

        Assert.DoesNotContain(_discord.Calls, c => c.Method == "POST");
    }

    [Fact]
    public async Task The_image_is_rendered_once_for_several_channels()
    {
        var first = (await Channel(withWebhook: true)).Value;
        var second = new Data.TrackedChannel { ChannelId = 11, GuildId = 1, WebhookId = 556, WebhookToken = "jeton" };
        var card = ImageCard();

        await _publisher.PublishAsync(first, card);
        await _publisher.PublishAsync(second, card);

        Assert.Equal(1, _renderer.Banners);
        Assert.Equal(2, _discord.Uploads.Count);
    }

    [Fact]
    public async Task Deleted_channel()
    {
        _discord.Override = (_, endpoint) => endpoint == "channels/10"
            ? FakeDiscord.Error(HttpStatusCode.NotFound, 10003) : null;

        Assert.Equal(PublishResult.ChannelGone,
            await _publisher.PublishAsync((await Channel(withWebhook: false)).Value, Card()));
    }
}

public sealed class CommandRegistrationTests
{
    private static async Task<JsonElement[]> Register()
    {
        var discord = new FakeDiscord();
        await using var client = new DiscordRestClient(new DiscordRestConfig { RestClientProvider = discord.Provider });
        await client.LoginAsync(TokenType.Bot, "faux-jeton", validateToken: false);

        using var world = new World();
        using var services = new ServiceCollection()
            .AddSingleton(world.Tracking)
            .AddSingleton(new EmojiMapper())
            .AddSingleton<IRiotApiClient>(world.Riot)
            .AddSingleton<IDataDragonService>(new FakeDataDragon())
            .AddSingleton<IMatchImageRenderer>(new FakeRenderer())
            .BuildServiceProvider();
        using var interactions = new InteractionService(client);
        await interactions.AddModulesAsync(typeof(PlayerCommands).Assembly, services);
        Assert.Contains(interactions.ComponentCommands, c => c.Name.StartsWith("scoreboard:"));

        await interactions.RegisterCommandsGloballyAsync();

        var json = discord.Calls.Single(c => c is { Method: "PUT", Endpoint: "applications/900/commands" }).Json!;
        return JsonDocument.Parse(json).RootElement.EnumerateArray().ToArray();
    }

    private static string Text(JsonElement element, string name) => element.GetProperty(name).GetString()!;

    private static bool Flag(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static JsonElement[] Options(JsonElement command) =>
        command.TryGetProperty("options", out var options) && options.ValueKind == JsonValueKind.Array
            ? options.EnumerateArray().ToArray() : [];

    private static (string, int, bool)[] Shape(JsonElement command) =>
        Options(command).Select(o => (Text(o, "name"), o.GetProperty("type").GetInt32(), Flag(o, "required"))).ToArray();

    [Fact]
    public async Task Five_slash_commands_with_their_options_and_permissions()
    {
        var commands = (await Register()).ToDictionary(c => Text(c, "name"));

        Assert.Equal(["channel-add", "channel-remove", "list", "register", "unregister"], commands.Keys.Order());
        // 3 = texte, 6 = utilisateur, 7 = salon ; les obligatoires d'abord.
        Assert.Equal([("riot_id", 3, true), ("region", 3, true), ("discord_user", 6, false)], Shape(commands["register"]));
        Assert.Equal([("riot_id", 3, true)], Shape(commands["unregister"]));
        Assert.True(Flag(Options(commands["unregister"])[0], "autocomplete"));
        Assert.Empty(Shape(commands["list"]));
        var choices = Options(commands["register"])[1].GetProperty("choices").EnumerateArray().Select(c => Text(c, "name"));
        Assert.Equal(Enum.GetNames<RiotRegion>(), choices);
        Assert.Equal(15, choices.Count());

        foreach (var name in new[] { "channel-add", "channel-remove" })
        {
            Assert.Equal([("channel", 7, true)], Shape(commands[name]));
            Assert.Equal([0, 5], Options(commands[name])[0].GetProperty("channel_types").EnumerateArray().Select(t => t.GetInt32()).Order());
            // 32 = Gérer le serveur.
            Assert.Equal("32", commands[name].GetProperty("default_member_permissions").ToString());
        }

        foreach (var command in commands.Values)
        {
            Assert.Equal([0], command.GetProperty("contexts").EnumerateArray().Select(c => c.GetInt32()));
            Assert.Equal([0], command.GetProperty("integration_types").EnumerateArray().Select(c => c.GetInt32()));
        }
        foreach (var name in new[] { "register", "unregister", "list" })
            Assert.True(!commands[name].TryGetProperty("default_member_permissions", out var permissions)
                        || permissions.ValueKind == JsonValueKind.Null);
    }
}

public sealed class LoginTests
{
    private static async Task Login(FakeDiscord discord)
    {
        await using var client = new DiscordSocketClient(new DiscordSocketConfig { RestClientProvider = discord.Provider });
        using var interactions = new InteractionService(client);
        using var world = new World();
        using var services = new ServiceCollection().BuildServiceProvider();
        var bot = new DiscordBotService(client, interactions, world.Tracking, new DiscordReadiness(), services,
            Microsoft.Extensions.Options.Options.Create(new Configuration.DiscordOptions { Token = "faux-jeton" }),
            new ListLogger<DiscordBotService>());
        await bot.LoginAsync();
    }

    [Fact]
    public async Task A_valid_token_logs_in_before_the_gateway_is_ready() => await Login(new FakeDiscord());

    [Fact]
    public async Task A_refused_token_is_an_unauthorized_HttpException()
    {
        var discord = new FakeDiscord
        {
            Override = (_, _) => (HttpStatusCode.Unauthorized, """{"code":0,"message":"401: Unauthorized"}""")
        };

        var error = await Assert.ThrowsAsync<Discord.Net.HttpException>(() => Login(discord));

        Assert.Equal(HttpStatusCode.Unauthorized, error.HttpCode);
    }
}
