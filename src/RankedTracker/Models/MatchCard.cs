namespace RankedTracker.Models;

public sealed record CardField(string Name, string Value, bool Inline = true);

public sealed record MatchCard
{
    public required string MatchId { get; init; }
    public required string PlayerName { get; init; }
    public string? AvatarUrl { get; init; }
    public required string Title { get; init; }
    public required uint Color { get; init; }
    public required string Description { get; init; }
    public string? ThumbnailUrl { get; init; }
    public required DateTimeOffset Timestamp { get; init; }
    public required IReadOnlyList<CardField> Fields { get; init; }
    public required string Footer { get; init; }
    public string? MatchPageUrl { get; init; }

    /// <summary>Image de la partie ; null : publication en embed.</summary>
    public BannerModel? Banner { get; init; }
    /// <summary>Ligne de texte qui accompagne l'image (notifications, recherche).</summary>
    public string Content { get; init; } = "";
    public string AltText { get; init; } = "";
    public string FileName { get; init; } = "match.png";
}
