using System.Globalization;
using System.Text;
using SkiaSharp;

namespace RankedTracker.Services.Rendering;

/// <summary>Morceau de ligne : texte d'un seul style.</summary>
internal readonly record struct Span(string Text, Weight Weight, float Size, SKColor Color, float Gap = 0);

/// <summary>Les quelques formes dont les images ont besoin, au-dessus d'un canevas Skia.</summary>
internal sealed class Painter(SKCanvas canvas, IReadOnlyDictionary<string, SKImage> images)
{
    /// <summary>En dessous, illisible une fois l'image réduite de moitié.</summary>
    public const float MinSize = 22;

    private static readonly SKSamplingOptions Sampling = new(SKFilterMode.Linear, SKMipmapMode.Linear);

    public SKCanvas Canvas { get; } = canvas;

    public SKImage? Image(string? url) => url is not null && images.TryGetValue(url, out var image) ? image : null;

    public void Fill(SKRect rect, float radius, SKColor color)
    {
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        Canvas.DrawRoundRect(rect, radius, radius, paint);
    }

    public void Stroke(SKRect rect, float radius, SKColor color, float width)
    {
        using var paint = new SKPaint { Color = color, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = width };
        Canvas.DrawRoundRect(rect, radius, radius, paint);
    }

    public void Gradient(SKRect rect, float fromX, float toX, SKColor[] colors, float[] stops)
    {
        using var shader = SKShader.CreateLinearGradient(new SKPoint(fromX, 0), new SKPoint(toX, 0), colors, stops,
            SKShaderTileMode.Clamp);
        using var paint = new SKPaint { Shader = shader, IsDither = true };
        Canvas.DrawRect(rect, paint);
    }

    /// <summary>Image aux coins arrondis, ou case de remplacement discrète.</summary>
    /// <param name="zoom">Part rognée sur chaque bord : les portraits du jeu ont un liseré sombre.</param>
    public void Icon(string? url, SKRect rect, float radius, float zoom = 0)
    {
        if (Image(url) is not { } image)
        {
            Placeholder(rect, radius);
            return;
        }

        using var clip = new SKRoundRect(rect, radius);
        Canvas.Save();
        Canvas.ClipRoundRect(clip, SKClipOperation.Intersect, true);
        var source = SKRect.Create(image.Width * zoom, image.Height * zoom,
            image.Width * (1 - 2 * zoom), image.Height * (1 - 2 * zoom));
        using var paint = new SKPaint { IsAntialias = true };
        Canvas.DrawImage(image, source, rect, Sampling, paint);
        Canvas.Restore();
    }

    public void Placeholder(SKRect rect, float radius)
    {
        Fill(rect, radius, Theme.Neutral);
        using var paint = new SKPaint { Color = Theme.Muted.WithAlpha(110), IsAntialias = true };
        Canvas.DrawCircle(rect.MidX, rect.MidY, Math.Max(2, rect.Width * 0.08f), paint);
    }

    /// <summary>Image entière, proportions gardées, centrée dans le cadre.</summary>
    public void Contain(SKImage image, SKRect box)
    {
        var scale = Math.Min(box.Width / image.Width, box.Height / image.Height);
        var (width, height) = (image.Width * scale, image.Height * scale);
        using var paint = new SKPaint { IsAntialias = true };
        Canvas.DrawImage(image, SKRect.Create(box.MidX - width / 2, box.MidY - height / 2, width, height), Sampling, paint);
    }

    /// <summary>Image couvrant tout le cadre ; <paramref name="focus"/> : hauteur gardée (0 haut, 1 bas).</summary>
    public void Cover(SKImage image, SKRect box, float focus)
    {
        var scale = Math.Max(box.Width / image.Width, box.Height / image.Height);
        var (width, height) = (image.Width * scale, image.Height * scale);
        var target = SKRect.Create(box.MidX - width / 2, box.Top - (height - box.Height) * focus, width, height);
        using var paint = new SKPaint { IsAntialias = true };
        Canvas.DrawImage(image, target, Sampling, paint);
    }

    public float Measure(string text, Weight weight, float size) =>
        Runs(text, weight).Sum(run => Width(run.Text, run.Face, size));

    public float Measure(IReadOnlyList<Span> spans) => spans.Sum(s => s.Gap + Measure(s.Text, s.Weight, s.Size));

    /// <summary>Texte posé sur sa ligne de base ; renvoie la largeur occupée.</summary>
    public float Text(string text, float x, float baseline, Weight weight, float size, SKColor color,
        SKTextAlign align = SKTextAlign.Left, float maxWidth = float.MaxValue)
    {
        while (size > MinSize && Measure(text, weight, size) > maxWidth)
            size--;
        text = Truncate(text, weight, size, maxWidth);

        var total = Measure(text, weight, size);
        var left = align switch
        {
            SKTextAlign.Center => x - total / 2,
            SKTextAlign.Right => x - total,
            _ => x
        };

        using var paint = new SKPaint { Color = color, IsAntialias = true };
        foreach (var run in Runs(text, weight))
        {
            using var font = Font(run.Face, size);
            Canvas.DrawText(run.Text, left, baseline, SKTextAlign.Left, font, paint);
            left += font.MeasureText(run.Text);
        }
        return total;
    }

    public void Line(IReadOnlyList<Span> spans, float x, float baseline)
    {
        foreach (var span in spans)
        {
            x += span.Gap;
            x += Text(span.Text, x, baseline, span.Weight, span.Size, span.Color);
        }
    }

    /// <summary>Coupe par caractère visible, avec « … ».</summary>
    public string Truncate(string text, Weight weight, float size, float maxWidth)
    {
        if (Measure(text, weight, size) <= maxWidth)
            return text;

        var indexes = StringInfo.ParseCombiningCharacters(text);
        for (var count = indexes.Length - 1; count > 0; count--)
        {
            var cut = text[..indexes[count]].TrimEnd() + "…";
            if (Measure(cut, weight, size) <= maxWidth)
                return cut;
        }
        return "…";
    }

    private static SKFont Font(SKTypeface face, float size) =>
        new(face, size) { Subpixel = true, Edging = SKFontEdging.Antialias, Hinting = SKFontHinting.None };

    private static float Width(string text, SKTypeface face, float size)
    {
        using var font = Font(face, size);
        return font.MeasureText(text);
    }

    /// <summary>Découpe selon la police capable de dessiner chaque caractère.</summary>
    private static List<(string Text, SKTypeface Face)> Runs(string text, Weight weight)
    {
        var primary = Fonts.Get(weight);
        var runs = new List<(string, SKTypeface)>();
        var current = new StringBuilder();
        var face = primary;
        using var lookup = new SKFont(primary);

        foreach (var rune in text.EnumerateRunes())
        {
            // Sélecteurs de variante et liants suivent le caractère précédent.
            var next = rune.Value is 0x200D or >= 0xFE00 and <= 0xFE0F ? face
                : lookup.ContainsGlyph(rune.Value) ? primary
                : Fonts.Fallback(rune.Value) ?? primary;
            if (next != face && current.Length > 0)
            {
                runs.Add((current.ToString(), face));
                current.Clear();
            }
            face = next;
            current.Append(rune.ToString());
        }
        if (current.Length > 0)
            runs.Add((current.ToString(), face));
        return runs;
    }
}
