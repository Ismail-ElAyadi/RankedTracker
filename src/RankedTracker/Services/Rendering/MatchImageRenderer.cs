using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RankedTracker.Configuration;
using RankedTracker.Models;
using SkiaSharp;

namespace RankedTracker.Services.Rendering;

public interface IMatchImageRenderer
{
    /// <summary>PNG, ou null si les images sont désactivées ou impossibles à produire.</summary>
    Task<byte[]?> RenderBannerAsync(BannerModel model, CancellationToken ct = default);

    Task<byte[]?> RenderScoreboardAsync(ScoreboardModel model, CancellationToken ct = default);
}

public sealed class MatchImageRenderer(
    IImageAssets assets,
    IOptions<TrackingOptions> options,
    TimeProvider time,
    ILogger<MatchImageRenderer> logger) : IMatchImageRenderer
{
    private static readonly TimeSpan RenderTimeout = TimeSpan.FromSeconds(10);
    /// <summary>Au-delà, on dessine avec ce qui est arrivé.</summary>
    private static readonly TimeSpan DownloadBudget = TimeSpan.FromSeconds(7);

    public Task<byte[]?> RenderBannerAsync(BannerModel model, CancellationToken ct = default) =>
        RenderAsync(MatchBannerRenderer.Width, MatchBannerRenderer.Height, MatchBannerRenderer.Urls(model),
            model.SplashUrls, model.Rank?.EmblemUrl,
            (painter, splash) => MatchBannerRenderer.Draw(painter, model, splash), ct);

    public Task<byte[]?> RenderScoreboardAsync(ScoreboardModel model, CancellationToken ct = default) =>
        RenderAsync(ScoreboardRenderer.Width, ScoreboardRenderer.HeightOf(model), ScoreboardRenderer.Urls(model),
            [], null, (painter, _) => ScoreboardRenderer.Draw(painter, model), ct);

    private async Task<byte[]?> RenderAsync(int width, int height, IEnumerable<string?> urls,
        IReadOnlyList<string> backdrops, string? emblem, Action<Painter, SKImage?> draw, CancellationToken ct)
    {
        if (!options.Value.BannerEnabled)
            return null;
        try
        {
            // Hors du fil appelant : le décodage et le dessin ne doivent pas retenir la gateway.
            return await Task.Run(() => DrawAsync(width, height, urls, backdrops, emblem, draw, ct), ct)
                .WaitAsync(RenderTimeout, time, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("Image non générée ({Error}) : publication en texte.", ex.Message);
            return null;
        }
    }

    private async Task<byte[]> DrawAsync(int width, int height, IEnumerable<string?> urls,
        IReadOnlyList<string> backdrops, string? emblem, Action<Painter, SKImage?> draw, CancellationToken ct)
    {
        var images = new Dictionary<string, SKImage>();
        SKImage? splash = null;
        try
        {
            using (var budget = new CancellationTokenSource(DownloadBudget, time))
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, budget.Token))
            {
                var wanted = urls.OfType<string>().Distinct().ToList();
                var backdrop = FirstAsync(backdrops, linked.Token);
                var downloads = await Task.WhenAll(wanted.Select(url => TryGetAsync(url, linked.Token)));
                splash = Decode(await backdrop);
                ct.ThrowIfCancellationRequested();

                for (var i = 0; i < wanted.Count; i++)
                {
                    if (Decode(downloads[i]) is not { } image)
                        continue;
                    images[wanted[i]] = wanted[i] == emblem ? Trim(image) : image;
                }
            }

            using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul))
                ?? throw new InvalidOperationException("Surface de dessin indisponible.");
            surface.Canvas.Clear(SKColors.Transparent);
            draw(new Painter(surface.Canvas, images), splash);

            using var snapshot = surface.Snapshot();
            using var png = snapshot.Encode(SKEncodedImageFormat.Png, 100);
            return png.ToArray();
        }
        finally
        {
            splash?.Dispose();
            foreach (var image in images.Values)
                image.Dispose();
        }
    }

    private async Task<byte[]?> FirstAsync(IReadOnlyList<string> urls, CancellationToken ct)
    {
        foreach (var url in urls)
        {
            if (await TryGetAsync(url, ct) is { } bytes)
                return bytes;
        }
        return null;
    }

    private async Task<byte[]?> TryGetAsync(string url, CancellationToken ct)
    {
        try
        {
            return await assets.GetAsync(url, ct).WaitAsync(ct);
        }
        catch (Exception ex)
        {
            logger.LogDebug("Image ignorée : {Error}", ex.Message);
            return null;
        }
    }

    private SKImage? Decode(byte[]? bytes)
    {
        if (bytes is null)
            return null;
        // Décodage complet d'abord : un fichier abîmé doit donner une case vide, pas un dessin raté.
        try
        {
            using var bitmap = SKBitmap.Decode(bytes);
            return bitmap is null ? null : SKImage.FromBitmap(bitmap);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            logger.LogDebug("Image illisible : {Error}", ex.Message);
            return null;
        }
    }

    /// <summary>Les emblèmes de rang sont entourés de vide : sans rognage ils seraient minuscules.</summary>
    private static SKImage Trim(SKImage image)
    {
        using var bitmap = SKBitmap.FromImage(image);
        var pixels = bitmap.Pixels;
        int left = bitmap.Width, top = bitmap.Height, right = 0, bottom = 0;
        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                if (pixels[y * bitmap.Width + x].Alpha <= 24)
                    continue;
                (left, top) = (Math.Min(left, x), Math.Min(top, y));
                (right, bottom) = (Math.Max(right, x + 1), Math.Max(bottom, y + 1));
            }
        }
        if (right <= left || bottom <= top || image.Subset(new SKRectI(left, top, right, bottom)) is not { } trimmed)
            return image;
        image.Dispose();
        return trimmed;
    }
}
