using Discord;
using Discord.Interactions;
using Discord.Net;
using Discord.Rest;
using Discord.WebSocket;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RankedTracker.Configuration;
using RankedTracker.Data;
using RankedTracker.Services;
using RankedTracker.Services.Rendering;

// Sinon les accents se perdent dès que la sortie est redirigée.
Console.OutputEncoding = new System.Text.UTF8Encoding(false);

var root = ConfigurationSetup.ResolveRoot(Directory.GetCurrentDirectory(), AppContext.BaseDirectory);

IHost host;
try
{
    var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = args, ContentRootPath = root });
    builder.Configuration
        .AddUserSecrets(typeof(Program).Assembly, optional: true)
        .AddEnvironmentVariables();

    // Les journaux HTTP et SQL détaillés pourraient exposer des données sensibles.
    builder.Logging.AddFilter("System.Net.Http", LogLevel.Warning);
    builder.Logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.Warning);

    var services = builder.Services;
    services.AddBotOptions();
    services.AddSingleton(TimeProvider.System);

    services.AddDbContextFactory<BotDbContext>((provider, db) =>
    {
        var path = provider.GetRequiredService<IOptions<TrackingOptions>>().Value.DatabasePath;
        db.UseSqlite(new SqliteConnectionStringBuilder
        {
            DataSource = Path.GetFullPath(path, root),
            ForeignKeys = true
        }.ToString());
    });

    services.AddRiotClient();

    services.AddHttpClient(DataDragonService.HttpClientName, http => http.Timeout = TimeSpan.FromSeconds(15));
    services.AddSingleton<IDataDragonService, DataDragonService>();
    services.AddHttpClient(GameImageAssets.HttpClientName, http => http.Timeout = TimeSpan.FromSeconds(5));
    services.AddSingleton<IImageAssets>(provider => new GameImageAssets(
        provider.GetRequiredService<IHttpClientFactory>(), Path.Combine(root, "cache"),
        provider.GetRequiredService<ILogger<GameImageAssets>>()));
    services.AddSingleton<IMatchImageRenderer, MatchImageRenderer>();
    services.AddSingleton(provider => EmojiMapper.Load(Path.Combine(root, "emojis.json"),
        provider.GetRequiredService<ILogger<EmojiMapper>>()));

    services.AddSingleton(new DiscordSocketClient(new DiscordSocketConfig
    {
        GatewayIntents = GatewayIntents.Guilds,
        LogLevel = LogSeverity.Info
    }));
    services.AddSingleton(provider => new InteractionService(provider.GetRequiredService<DiscordSocketClient>(),
        new InteractionServiceConfig { DefaultRunMode = RunMode.Sync, ThrowOnError = false, LogLevel = LogSeverity.Info }));
    services.AddSingleton(new DiscordRestConfig());
    services.AddSingleton<DiscordReadiness>();
    services.AddSingleton<IMatchPublisher, DiscordMatchPublisher>();
    services.AddSingleton<SyncTrigger>();
    services.AddSingleton<TrackingService>();
    services.AddSingleton<MatchSyncService>();
    services.AddSingleton<DiscordBotService>();
    services.AddHostedService(provider => provider.GetRequiredService<DiscordBotService>());
    services.AddHostedService<MatchPollingWorker>();
    services.AddHostedService<DataDragonRefreshWorker>();

    host = builder.Build();
    // Validation avant le démarrage de l'hôte, qui sinon journaliserait une pile d'appels.
    host.Services.GetRequiredService<IStartupValidator>().Validate();
}
catch (Exception ex) when (ConfigurationSetup.Describe(ex) is { } failures)
{
    Console.Error.WriteLine("Configuration incomplète ou invalide :");
    foreach (var failure in failures.Where(f => f.Length > 0))
        Console.Error.WriteLine($"  - {failure}");
    Console.Error.WriteLine("Voir appsettings.example.json.");
    return 1;
}

using (host)
{
    try
    {
        var databases = host.Services.GetRequiredService<IDbContextFactory<BotDbContext>>();
        await using var db = await databases.CreateDbContextAsync();
        await db.Database.EnsureCreatedAsync();
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"Impossible d'ouvrir la base de données (Tracking:DatabasePath) : {ex.Message}");
        return 1;
    }

    try
    {
        await host.Services.GetRequiredService<DiscordBotService>().LoginAsync();
    }
    catch (Exception ex) when (ex is ArgumentException or HttpException { HttpCode: System.Net.HttpStatusCode.Unauthorized })
    {
        Console.Error.WriteLine("Jeton Discord refusé : vérifiez Discord:Token (portail développeur, onglet Bot).");
        return 1;
    }
    catch (Exception ex) when (ex is HttpException or HttpRequestException or TimeoutException)
    {
        Console.Error.WriteLine($"Connexion à Discord impossible : {ex.Message}");
        return 1;
    }

    await host.Services.GetRequiredService<IDataDragonService>().RefreshAsync();
    await host.RunAsync();
}

return 0;
