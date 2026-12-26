using System.Collections.Concurrent;
using SkiaSharp;

namespace RankedTracker.Services.Rendering;

internal enum Weight { Medium, SemiBold, Bold, ExtraBold }

/// <summary>Barlow Condensed embarquée, plus les polices du système pour les caractères qu'elle n'a pas.</summary>
internal static class Fonts
{
    private static readonly Lazy<SKTypeface[]> Embedded = new(() => Enum.GetNames<Weight>().Select(Load).ToArray());
    private static readonly ConcurrentDictionary<int, Lazy<SKTypeface?>> Fallbacks = new();

    public static SKTypeface Get(Weight weight) => Embedded.Value[(int)weight];

    public static SKTypeface? Fallback(int codepoint) =>
        Fallbacks.GetOrAdd(codepoint, c => new Lazy<SKTypeface?>(() => SKFontManager.Default.MatchCharacter(c))).Value;

    private static SKTypeface Load(string weight)
    {
        using var stream = typeof(Fonts).Assembly.GetManifestResourceStream($"Fonts.BarlowCondensed-{weight}.ttf")
            ?? throw new InvalidOperationException($"Police {weight} absente de l'exécutable.");
        using var data = SKData.Create(stream);
        return SKTypeface.FromData(data);
    }
}
