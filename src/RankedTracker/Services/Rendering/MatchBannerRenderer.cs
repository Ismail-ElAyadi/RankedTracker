using RankedTracker.Models;
using SkiaSharp;

namespace RankedTracker.Services.Rendering;

/// <summary>La bannière d'une partie : 1100 × 300, quatre colonnes.</summary>
internal static class MatchBannerRenderer
{
    public const int Width = 1100;
    public const int Height = 300;

    private const float PanelLeft = 874, PanelRight = 1076, PanelCenter = (PanelLeft + PanelRight) / 2;
    private const float PanelText = PanelRight - PanelLeft - 14;

    public static IEnumerable<string?> Urls(BannerModel model) =>
        new[] { model.PortraitUrl, model.KeystoneUrl, model.StyleUrl, model.OpponentIconUrl, model.Rank?.EmblemUrl, model.Trinket?.Url }
            .Concat(model.SpellUrls)
            .Concat(model.Items.Select(i => i?.Url));

    public static void Draw(Painter p, BannerModel model, SKImage? splash)
    {
        var accent = Theme.Accent(model.Outcome);
        using var card = new SKRoundRect(SKRect.Create(Width, Height), 24);
        p.Canvas.ClipRoundRect(card, SKClipOperation.Intersect, true);

        Backdrop(p, splash, accent);
        Portrait(p, model, accent);
        Summary(p, model, accent);
        Stats(p, model, accent);
        Hero(p, model);
    }

    private static void Backdrop(Painter p, SKImage? splash, SKColor accent)
    {
        var all = SKRect.Create(Width, Height);
        p.Canvas.Clear(Theme.Background);
        if (splash is not null)
            p.Cover(splash, all, 0.22f);

        var tint = Mix(Theme.Background, accent, 0.14f);
        p.Gradient(all, 0, Width,
            [tint.WithAlpha(122), tint.WithAlpha(198), Theme.Background.WithAlpha(194), Theme.Background.WithAlpha(184)],
            [0, 0.19f, 0.55f, 1]);
        p.Gradient(all, 0, 340, [accent.WithAlpha(78), accent.WithAlpha(0)], [0, 1]);
        p.Fill(SKRect.Create(0, 0, 10, Height), 0, accent);
    }

    private static void Portrait(Painter p, BannerModel model, SKColor accent)
    {
        var portrait = SKRect.Create(46, 34, 132, 132);
        p.Icon(model.PortraitUrl, portrait, 18, 0.05f);
        p.Stroke(portrait, 18, accent, 4);

        var level = SKRect.Create(142, 147, 46, 32);
        p.Fill(level, 16, Theme.Background);
        p.Stroke(level, 16, accent, 3);
        p.Text(model.Level.ToString(System.Globalization.CultureInfo.InvariantCulture),
            level.MidX, level.MidY + 8, Weight.Bold, 23, Theme.Text, SKTextAlign.Center);

        var urls = model.SpellUrls.Concat([null, null]).Take(2).Concat([model.KeystoneUrl, model.StyleUrl]).ToList();
        for (var i = 0; i < urls.Count; i++)
        {
            var box = SKRect.Create(46 + i * 34, 217, 30, 30);
            if (i < 2)
            {
                p.Icon(urls[i], box, 7);
                continue;
            }
            // Les runes sont des pictogrammes détourés : un disque sombre les détache.
            p.Fill(box, 15, Theme.Background.WithAlpha(220));
            if (p.Image(urls[i]) is { } rune)
                p.Contain(rune, i == 2 ? box : SKRect.Inflate(box, -5, -5));
            else
                p.Placeholder(box, 15);
        }
    }

    private static void Summary(Painter p, BannerModel model, SKColor accent)
    {
        const float left = 214, width = 426;

        var title = p.Text(model.Outcome.ToString().ToUpperInvariant(), left, 66, Weight.ExtraBold, 48, accent);
        p.Text($"{model.Queue} · {model.Duration}", left + title + 14, 66, Weight.Medium, 25, Theme.Muted,
            maxWidth: width - title - 14);

        Matchup(p, model, left, 112, width);
        Kda(p, model, left, 172, width);

        for (var i = 0; i < 6; i++)
            Item(p, i < model.Items.Count ? model.Items[i] : null, SKRect.Create(left + i * 56, 206, 50, 50), 10);
        Item(p, model.Trinket, SKRect.Create(left + 6 * 56 + 10, 206, 50, 50), 25);
    }

    private static void Item(Painter p, ItemSlot? slot, SKRect box, float radius)
    {
        if (slot is null)
        {
            p.Fill(box, radius, Theme.Background.WithAlpha(185));
            p.Stroke(SKRect.Inflate(box, -0.75f, -0.75f), radius, Theme.Text.WithAlpha(34), 1.5f);
            return;
        }
        p.Icon(slot.Url, box, radius);
        p.Stroke(SKRect.Inflate(box, -0.75f, -0.75f), radius, Theme.Text.WithAlpha(52), 1.5f);
    }

    private static void Matchup(Painter p, BannerModel model, float left, float baseline, float width)
    {
        const float icon = 28;
        var champion = model.ChampionName;
        var opponent = model.OpponentName;
        var prefix = opponent is null ? model.Role : $"{model.Role} · vs";
        var iconRoom = opponent is null ? 0 : icon + 12;

        float Needed(float big, float small) =>
            p.Measure(champion, Weight.SemiBold, big)
            + (prefix is null ? 0 : 12 + p.Measure(prefix, Weight.Medium, small))
            + iconRoom
            + (opponent is null ? 0 : p.Measure(opponent, Weight.SemiBold, small));

        float size = 30, secondary = 25;
        while (size > 24 && Needed(size, secondary) > width)
            (size, secondary) = (size - 1, Math.Max(Painter.MinSize, secondary - 0.5f));

        if (Needed(size, secondary) > width && opponent is not null)
        {
            var room = width - (Needed(size, secondary) - p.Measure(opponent, Weight.SemiBold, secondary));
            opponent = p.Truncate(opponent, Weight.SemiBold, secondary, Math.Max(70, room));
        }
        if (Needed(size, secondary) > width)
        {
            var room = width - (Needed(size, secondary) - p.Measure(champion, Weight.SemiBold, size));
            champion = p.Truncate(champion, Weight.SemiBold, size, room);
        }

        var x = left + p.Text(champion, left, baseline, Weight.SemiBold, size, Theme.Text);
        if (prefix is not null)
            x += 12 + p.Text(prefix, x + 12, baseline, Weight.Medium, secondary, Theme.Muted);
        if (opponent is null)
            return;

        var box = SKRect.Create(x + 7, baseline - 23, icon, icon);
        p.Icon(model.OpponentIconUrl, box, 8, 0.06f);
        p.Text(opponent, box.Right + 5, baseline, Weight.SemiBold, secondary, Theme.Text);
    }

    private static void Kda(Painter p, BannerModel model, float left, float baseline, float width)
    {
        Span Number(int value, SKColor color, float gap) =>
            new(value.ToString(System.Globalization.CultureInfo.InvariantCulture), Weight.ExtraBold, 48, color, gap);
        Span Slash() => new("/", Weight.Medium, 40, Theme.Muted.WithAlpha(150), 10);

        var spans = new List<Span>
        {
            Number(model.Kills, Theme.Text, 0), Slash(), Number(model.Deaths, Theme.Deaths, 10), Slash(),
            Number(model.Assists, Theme.Text, 10)
        };
        spans.Add(new Span(model.KdaRatio, Weight.SemiBold, 27, Theme.Muted, 18));
        if (p.Measure(spans) <= width)
            p.Line(spans, left, baseline);
        else
            p.Line(spans.Take(5).ToList(), left, baseline);
    }

    private static void Stats(Painter p, BannerModel model, SKColor accent)
    {
        const float left = 668, right = 850;

        void Row(string label, string value, float baseline)
        {
            var used = p.Text(label, left, baseline, Weight.Medium, 24, Theme.Muted);
            p.Text(value, right, baseline, Weight.Bold, 34, Theme.Text, SKTextAlign.Right, right - left - used - 10);
        }

        Row("CS/min", model.CsPerMinute, 90);
        Row("KP", model.KillParticipation, 148);
        Row(model.DamageLabel, model.DamageValue, 206);

        foreach (var y in new[] { 107f, 165f })
            p.Fill(SKRect.Create(left, y, right - left, 1.5f), 0, Theme.Text.WithAlpha(30));

        var track = SKRect.Create(left, 222, right - left, 10);
        p.Fill(track, 5, Theme.Text.WithAlpha(38));
        if (model.DamageShare > 0)
            p.Fill(SKRect.Create(left, 222, (float)Math.Max(10, track.Width * model.DamageShare), 10), 5, accent);
    }

    /// <summary>Colonne de droite : ce qu'on regarde en premier, sans jamais laisser de trou.</summary>
    private static void Hero(Painter p, BannerModel model)
    {
        var panel = new SKRect(PanelLeft, 14, PanelRight, Height - 14);
        p.Fill(panel, 18, new SKColor(0, 0, 0, 125));
        p.Stroke(panel, 18, Theme.Text.WithAlpha(28), 1.5f);

        var ranked = model.Rank is { EmblemUrl: not null };
        // Sans badge (remake), le contenu descend pour rester centré.
        var shift = model.Badge is null ? 18f : 0;

        if (model.Lp is { } lp && ranked)
        {
            LpValue(p, lp, 71 + shift, 64);
            var top = 79 + shift;
            if (lp.GroupedGames is { } games)
            {
                Grouped(p, games, 96 + shift);
                top = 101 + shift;
            }
            RankBlock(p, model.Rank!, new SKRect(PanelCenter - 66, top, PanelCenter + 66, 164 + shift), 193 + shift, shift);
        }
        else if (ranked)
        {
            RankBlock(p, model.Rank!, new SKRect(PanelCenter - 80, 26 + shift, PanelCenter + 80, 156 + shift), 190 + shift, shift);
        }
        else if (model.Lp is { } alone)
        {
            LpValue(p, alone, 142, 82);
            if (alone.GroupedGames is { } games)
                Grouped(p, games, 180);
            if (model.Rank is { } unranked)
                p.Text(unranked.Name, PanelCenter, 210, Weight.Bold, 26, Theme.Muted, SKTextAlign.Center, PanelText);
        }
        else if (model.Rank is { } unranked)
        {
            p.Text(unranked.Name, PanelCenter, 144 + shift, Weight.ExtraBold, 42, Theme.Text, SKTextAlign.Center, PanelText);
        }
        else if (model.Badge is { } score)
        {
            p.Text("SCORE", PanelCenter, 58, Weight.SemiBold, 26, Theme.Muted, SKTextAlign.Center);
            p.Text(score.Score.ToString(System.Globalization.CultureInfo.InvariantCulture), PanelCenter, 172,
                Weight.ExtraBold, 128, Theme.Text, SKTextAlign.Center, PanelText);
            p.Text("sur 100", PanelCenter, 210, Weight.Medium, 25, Theme.Muted, SKTextAlign.Center);
        }
        else
        {
            // Un remake ne change jamais les LP.
            p.Text("0 LP", PanelCenter, 172, Weight.ExtraBold, 68, Theme.Remake, SKTextAlign.Center);
        }

        if (model.Badge is { } badge)
            BadgePill(p, badge, new SKRect(PanelLeft + 14, 240, PanelRight - 14, 276), model.Lp is not null || model.Rank is not null);
    }

    private static void Grouped(Painter p, int games, float baseline) =>
        p.Text($"{games} parties", PanelCenter, baseline, Weight.SemiBold, 23, Theme.Muted, SKTextAlign.Center);

    private static void LpValue(Painter p, BannerLp lp, float baseline, float size)
    {
        var color = lp.Sign > 0 ? Theme.Gain : lp.Sign < 0 ? Theme.Loss : Theme.Text;
        List<Span> Spans(float s)
        {
            var spans = new List<Span>();
            if (lp.Estimated)
                spans.Add(new Span("≈", Weight.Bold, s * 0.72f, color));
            spans.Add(new Span(lp.Text, Weight.ExtraBold, s, color, lp.Estimated ? 6 : 0));
            spans.Add(new Span("LP", Weight.Bold, Math.Max(Painter.MinSize, s * 0.46f), color, 7));
            return spans;
        }

        while (size > 40 && p.Measure(Spans(size)) > PanelText)
            size--;
        var line = Spans(size);
        p.Line(line, PanelCenter - p.Measure(line) / 2, baseline);
    }

    private static void RankBlock(Painter p, BannerRank rank, SKRect emblem, float nameBaseline, float shift)
    {
        if (p.Image(rank.EmblemUrl) is { } image)
            p.Contain(image, emblem);
        else
            p.Placeholder(SKRect.Create(PanelCenter - emblem.Height / 2, emblem.Top, emblem.Height, emblem.Height), emblem.Height / 2);

        if (rank.Change is { } change)
        {
            var color = change == "PROMOTION" ? Theme.Gain : Theme.Loss;
            var half = p.Measure(change, Weight.ExtraBold, 22) / 2 + 12;
            var pill = new SKRect(PanelCenter - half, emblem.Bottom - 22, PanelCenter + half, emblem.Bottom + 4);
            p.Fill(pill, 13, color);
            p.Text(change, PanelCenter, pill.MidY + 8, Weight.ExtraBold, 22, Theme.Background, SKTextAlign.Center);
        }

        p.Text(rank.Name, PanelCenter, nameBaseline, Weight.Bold, 29, Theme.Text, SKTextAlign.Center, PanelText);
        if (rank.LpText is not null)
            p.Text(rank.LpText, PanelCenter, 218 + shift, Weight.SemiBold, 25, Theme.Muted, SKTextAlign.Center, PanelText);

        if (rank.Progress is not { } progress)
            return;
        var track = SKRect.Create(PanelLeft + 28, 225 + shift, PanelRight - PanelLeft - 56, 6);
        p.Fill(track, 3, Theme.Text.WithAlpha(40));
        if (progress > 0)
            p.Fill(SKRect.Create(track.Left, track.Top, (float)Math.Max(6, track.Width * progress), 6), 3, Theme.Text);
    }

    private static void BadgePill(Painter p, Badge badge, SKRect box, bool withScore)
    {
        var (fill, ink) = badge.Kind switch
        {
            BadgeKind.Mvp => (Theme.Gold, Theme.Background),
            BadgeKind.Ace => (Theme.Ace, Theme.Background),
            _ => (Theme.Neutral, Theme.Text)
        };
        p.Fill(box, 12, fill);

        var spans = new List<Span> { new(badge.Text, Weight.ExtraBold, 28, ink) };
        if (withScore)
        {
            spans.Add(new Span("·", Weight.Bold, 26, ink.WithAlpha(150), 10));
            spans.Add(new Span(badge.Score.ToString(System.Globalization.CultureInfo.InvariantCulture), Weight.Bold, 28, ink, 10));
        }
        p.Line(spans, box.MidX - p.Measure(spans) / 2, box.MidY + 10);
    }

    private static SKColor Mix(SKColor a, SKColor b, float part) => new(
        (byte)(a.Red + (b.Red - a.Red) * part),
        (byte)(a.Green + (b.Green - a.Green) * part),
        (byte)(a.Blue + (b.Blue - a.Blue) * part));
}
