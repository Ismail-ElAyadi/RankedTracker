using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace RankedTracker.Configuration;

public static class ConfigurationSetup
{
    /// <summary>Dossier courant s'il contient appsettings.json, sinon le dossier de l'exécutable.</summary>
    public static string ResolveRoot(string currentDirectory, string baseDirectory) =>
        File.Exists(Path.Combine(currentDirectory, "appsettings.json")) ? currentDirectory : baseDirectory;

    public static IServiceCollection AddBotOptions(this IServiceCollection services)
    {
        services.AddOptions<DiscordOptions>().BindConfiguration(DiscordOptions.Section)
            .Validate(o => IsFilled(o.Token, DiscordOptions.ExampleToken),
                "Jeton Discord absent : renseignez Discord:Token (appsettings.json, User Secrets ou variable Discord__Token).")
            .ValidateOnStart();

        services.AddOptions<RiotOptions>().BindConfiguration(RiotOptions.Section)
            .Validate(o => IsFilled(o.ApiKey, RiotOptions.ExampleApiKey),
                "Clé Riot absente : renseignez Riot:ApiKey (appsettings.json, User Secrets ou variable Riot__ApiKey).")
            .Validate(o => o.RequestsPerSecond >= 1 && o.RequestsPerTwoMinutes >= 1,
                "Riot:RequestsPerSecond et Riot:RequestsPerTwoMinutes doivent valoir au moins 1.")
            .Validate(o => o.MaxRetries >= 0, "Riot:MaxRetries ne peut pas être négatif.")
            .ValidateOnStart();

        services.AddOptions<TrackingOptions>().BindConfiguration(TrackingOptions.Section)
            .Validate(o => o.PollIntervalMinutes is >= 1 and <= 1440, "Tracking:PollIntervalMinutes doit être entre 1 et 1440.")
            .Validate(o => o.InitialMatchCount is >= 0 and <= 100, "Tracking:InitialMatchCount doit être entre 0 et 100.")
            .Validate(o => o.MaxCatchUpMatches >= 1, "Tracking:MaxCatchUpMatches doit valoir au moins 1.")
            .Validate(o => o.RankSettleMinutes >= 0, "Tracking:RankSettleMinutes ne peut pas être négatif.")
            .Validate(o => o.RankRefreshMinutes >= 1, "Tracking:RankRefreshMinutes doit valoir au moins 1.")
            .Validate(o => o.MaxPlayersPerGuild >= 1, "Tracking:MaxPlayersPerGuild doit valoir au moins 1.")
            .Validate(o => !string.IsNullOrWhiteSpace(o.DatabasePath), "Tracking:DatabasePath est vide.")
            .Validate(o => !string.IsNullOrWhiteSpace(o.DataDragonLocale), "Tracking:DataDragonLocale est vide.")
            .ValidateOnStart();

        // Migration : l'ancien défaut recopié tel quel n'était pas un choix de l'utilisateur.
        services.PostConfigure<TrackingOptions>(o =>
        {
            if (o.MatchPageUrlTemplate == TrackingOptions.LegacyMatchPageUrlTemplate)
                o.MatchPageUrlTemplate = TrackingOptions.DefaultMatchPageUrlTemplate;
        });

        return services;
    }

    /// <summary>Messages lisibles d'une erreur de configuration, ou null si l'exception est d'une autre nature.</summary>
    public static IReadOnlyList<string>? Describe(Exception exception) => exception switch
    {
        OptionsValidationException validation => validation.Failures.ToList(),
        AggregateException aggregate when aggregate.InnerExceptions.All(e => e is OptionsValidationException) =>
            aggregate.InnerExceptions.Cast<OptionsValidationException>().SelectMany(e => e.Failures).ToList(),
        InvalidDataException or InvalidOperationException or FormatException =>
            [exception.Message, exception.InnerException?.Message ?? ""],
        _ => null
    };

    private static bool IsFilled(string? value, string example) =>
        !string.IsNullOrWhiteSpace(value) && !string.Equals(value.Trim(), example, StringComparison.OrdinalIgnoreCase);
}
