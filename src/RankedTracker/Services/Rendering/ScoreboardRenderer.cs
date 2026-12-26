using System.Globalization;
using RankedTracker.Models;
using SkiaSharp;

namespace RankedTracker.Services.Rendering;

/// <summary>Le tableau des dix joueurs, 1100 px de large.</summary>
internal static class ScoreboardRenderer
{
    public const int Width = 1100;
    private const float Top = 58, Header = 48, Row = 62, Gap = 14, Bottom = 14;

    private const float NameLeft = 122, KdaCenter = 392, BarLeft = 468, DamageRight = 626, CsRight = 682, ItemsLeft = 698;

    public static int HeightOf(ScoreboardModel model) =>
        (int)(Top + model.Teams.Sum(t => Header + t.Rows.Count * Row + 8) + Math.Max(0, model.Teams.Count - 1) * Gap + Bottom);

    public static IEnumerable<string?> Urls(ScoreboardModel model) => model.Teams.SelectMany(t => t.Rows)
        .SelectMany(r => r.SpellUrls.Append(r.PortraitUrl).Concat(r.Items.Select(i => i?.Url)));

    public static void Draw(Painter p, ScoreboardModel model)
    {
        var all = SKRect.Create(Width, HeightOf(model));
        using var card = new SKRoundRect(all, 24);
        p.Canvas.ClipRoundRect(card, SKClipOperation.Intersect, true);
        p.Canvas.Clear(Theme.Background);

        var title = p.Text("SCOREBOARD", 24, 41, Weight.ExtraBold, 34, Theme.Text);
        p.Text($"{model.Queue} · {model.Duration}", 24 + title + 14, 41, Weight.Medium, 25, Theme.Muted);

        var y = Top;
        foreach (var team in model.Teams)
            y = Team(p, team, y) + Gap;
    }

    private static float Team(Painter p, ScoreboardTeam team, float top)
    {
        var accent = Theme.Accent(team.Outcome);
        var bottom = top + Header + team.Rows.Count * Row + 8;
        var block = new SKRect(12, top, Width - 12, bottom);
        p.Fill(block, 16, accent.WithAlpha(22));
        p.Fill(new SKRect(block.Left, top, block.Right, top + Header), 16, accent.WithAlpha(40));
        p.Fill(SKRect.Create(block.Left, top + 14, 5, bottom - top - 28), 2.5f, accent);

        var baseline = top + 33;
        var result = p.Text(team.Outcome.ToString().ToUpperInvariant(), 28, baseline, Weight.ExtraBold, 30, accent);
        p.Text($"{(team.Blue ? "Bleu" : "Rouge")} · {team.Kills} kills · {team.Gold} or",
            28 + result + 14, baseline, Weight.SemiBold, 24, Theme.Muted, maxWidth: KdaCenter - 28 - result - 14 - 28);
        p.Text("KDA", KdaCenter, baseline, Weight.SemiBold, 22, Theme.Muted, SKTextAlign.Center);
        p.Text("Dégâts", DamageRight, baseline, Weight.SemiBold, 22, Theme.Muted, SKTextAlign.Right);
        p.Text("CS", CsRight, baseline, Weight.SemiBold, 22, Theme.Muted, SKTextAlign.Right);
        p.Text("Objets", ItemsLeft, baseline, Weight.SemiBold, 22, Theme.Muted);

        for (var i = 0; i < team.Rows.Count; i++)
        {
            var y = top + Header + 4 + i * Row;
            if (i % 2 == 1)
                p.Fill(new SKRect(22, y, Width - 22, y + Row), 10, Theme.Text.WithAlpha(10));
            Player(p, team.Rows[i], y, accent);
        }
        return bottom;
    }

    private static void Player(Painter p, ScoreboardRow row, float top, SKColor accent)
    {
        var middle = top + Row / 2;
        var baseline = middle + 9;

        p.Icon(row.PortraitUrl, SKRect.Create(24, middle - 25, 50, 50), 11, 0.06f);
        var level = SKRect.Create(56, middle + 3, 30, 26);
        p.Fill(level, 8, Theme.Background);
        p.Text(row.Level.ToString(CultureInfo.InvariantCulture), level.MidX, level.MidY + 8, Weight.Bold, 22,
            Theme.Text, SKTextAlign.Center);

        for (var i = 0; i < 2; i++)
            p.Icon(i < row.SpellUrls.Count ? row.SpellUrls[i] : null, SKRect.Create(90, middle - 25 + i * 26, 24, 24), 5);

        p.Text(row.Player, NameLeft, baseline, Weight.SemiBold, 27, Theme.Text, maxWidth: 200);
        p.Text(row.Kda, KdaCenter, baseline, Weight.Bold, 27, Theme.Text, SKTextAlign.Center, 124);

        var track = SKRect.Create(BarLeft, middle - 5, 88, 10);
        p.Fill(track, 5, Theme.Text.WithAlpha(34));
        if (row.DamageShare > 0)
            p.Fill(SKRect.Create(BarLeft, middle - 5, (float)Math.Max(10, track.Width * row.DamageShare), 10), 5, accent);
        p.Text(row.Damage, DamageRight, baseline, Weight.SemiBold, 25, Theme.Text, SKTextAlign.Right);
        p.Text(row.Cs, CsRight, baseline, Weight.SemiBold, 25, Theme.Muted, SKTextAlign.Right);

        for (var i = 0; i < 7; i++)
        {
            var box = SKRect.Create(ItemsLeft + i * 43, middle - 20, 40, 40);
            var slot = i < row.Items.Count ? row.Items[i] : null;
            var radius = i == 6 ? 20 : 8;
            if (slot is null)
                p.Fill(box, radius, Theme.Text.WithAlpha(18));
            else
                p.Icon(slot.Url, box, radius);
        }

        if (row.Badge is not { } badge)
            return;
        var (fill, ink) = badge.Kind switch
        {
            BadgeKind.Mvp => (Theme.Gold, Theme.Background),
            BadgeKind.Ace => (Theme.Ace, Theme.Background),
            _ => (Theme.Neutral, Theme.Text)
        };
        var pill = SKRect.Create(1010, middle - 16, 66, 32);
        p.Fill(pill, 9, fill);
        p.Text(badge.Text, pill.MidX, pill.MidY + 9, Weight.ExtraBold, 24, ink, SKTextAlign.Center);
    }
}
