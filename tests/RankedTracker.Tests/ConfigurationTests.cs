using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RankedTracker.Configuration;

namespace RankedTracker.Tests;

public sealed class ConfigurationTests
{
    private static IReadOnlyList<string>? Validate(Dictionary<string, string?> values)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(values).Build());
        services.AddBotOptions();
        using var provider = services.BuildServiceProvider();
        try
        {
            provider.GetRequiredService<IStartupValidator>().Validate();
            return null;
        }
        catch (Exception ex)
        {
            return ConfigurationSetup.Describe(ex);
        }
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", " ")]
    [InlineData("VOTRE_TOKEN_DISCORD", "RGAPI-VOTRE-CLE")]
    public void Missing_or_example_secrets_are_reported_in_French(string? token, string? key)
    {
        var failures = Validate(new() { ["Discord:Token"] = token, ["Riot:ApiKey"] = key })!;

        Assert.Contains(failures, f => f.StartsWith("Jeton Discord absent"));
        Assert.Contains(failures, f => f.StartsWith("Clé Riot absente"));
    }

    [Fact]
    public void Filled_secrets_pass() => Assert.Null(Validate(new() { ["Discord:Token"] = "abc", ["Riot:ApiKey"] = "RGAPI-x" }));

    [Fact]
    public void Example_file_loads_and_matches_the_defaults()
    {
        var configuration = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.example.json"), optional: false)
            .Build();

        Assert.Equivalent(new TrackingOptions(), configuration.GetSection("Tracking").Get<TrackingOptions>(), strict: true);
        var riot = configuration.GetSection("Riot").Get<RiotOptions>()!;
        Assert.Equivalent(new RiotOptions { ApiKey = RiotOptions.ExampleApiKey }, riot, strict: true);
        Assert.Equal(DiscordOptions.ExampleToken, configuration["Discord:Token"]);
        Assert.Null(configuration.GetSection("Discord").Get<DiscordOptions>()!.DevGuildId);
        // Toutes les clés existent dans le fichier d'exemple.
        foreach (var property in typeof(TrackingOptions).GetProperties())
            Assert.NotNull(configuration[$"Tracking:{property.Name}"]);
    }

    [Theory]
    [InlineData(null, TrackingOptions.DefaultMatchPageUrlTemplate)]
    [InlineData(TrackingOptions.LegacyMatchPageUrlTemplate, TrackingOptions.DefaultMatchPageUrlTemplate)]
    [InlineData("https://www.op.gg/{region}/{gameId}", "https://www.op.gg/{region}/{gameId}")]
    public void The_untouched_1_0_match_page_default_is_migrated(string? configured, string expected)
    {
        var values = new Dictionary<string, string?>();
        if (configured is not null)
            values["Tracking:MatchPageUrlTemplate"] = configured;
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(values).Build());
        services.AddBotOptions();
        using var provider = services.BuildServiceProvider();

        var options = provider.GetRequiredService<IOptions<TrackingOptions>>().Value;

        Assert.Equal(expected, options.MatchPageUrlTemplate);
        Assert.True(options.BannerEnabled);
    }

    [Fact]
    public void Root_is_the_current_directory_only_if_it_has_appsettings()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            Assert.Equal("base", ConfigurationSetup.ResolveRoot(directory.FullName, "base"));
            File.WriteAllText(Path.Combine(directory.FullName, "appsettings.json"), "{}");
            Assert.Equal(directory.FullName, ConfigurationSetup.ResolveRoot(directory.FullName, "base"));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
