using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace RankedTracker.Services;

/// <summary>Emojis unicode par défaut, remplaçables par des emojis de serveur via emojis.json.</summary>
public sealed class EmojiMapper
{
    private readonly IReadOnlyDictionary<string, string> _custom;

    public EmojiMapper(IReadOnlyDictionary<string, string>? custom = null) =>
        _custom = new Dictionary<string, string>(custom ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase);

    public static EmojiMapper Load(string path, ILogger? logger = null)
    {
        if (!File.Exists(path))
            return new EmojiMapper();
        try
        {
            var options = new JsonSerializerOptions { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
            return new EmojiMapper(JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path), options));
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            logger?.LogWarning("emojis.json illisible ({Error}) : emojis par défaut.", ex.Message);
            return new EmojiMapper();
        }
    }

    public string Rank(string? tier) => Custom($"rank:{tier ?? "UNRANKED"}") ?? tier?.ToUpperInvariant() switch
    {
        "IRON" => "⚙️",
        "BRONZE" => "🥉",
        "SILVER" => "🥈",
        "GOLD" => "🥇",
        "PLATINUM" => "💠",
        "EMERALD" => "🟢",
        "DIAMOND" => "💎",
        "MASTER" => "🔮",
        "GRANDMASTER" => "🏵️",
        "CHALLENGER" => "🏆",
        _ => "❔"
    };

    public string Role(string? position) => Custom($"role:{position}") ?? position?.ToUpperInvariant() switch
    {
        "TOP" => "🛡️",
        "JUNGLE" => "🌿",
        "MIDDLE" => "🔥",
        "BOTTOM" => "🏹",
        "UTILITY" => "✨",
        _ => ""
    };

    public string? Item(int itemId) => Custom($"item:{itemId}");

    public string? Champion(int championId) => Custom($"champion:{championId}");

    public string? Rune(int runeId) => Custom($"rune:{runeId}");

    private string? Custom(string key) =>
        _custom.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;
}
