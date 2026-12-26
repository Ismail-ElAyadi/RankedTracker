using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace RankedTracker.Services;

/// <summary>Icônes et illustrations du jeu, gardées sur disque et en mémoire.</summary>
public sealed class GameImageAssets(
    IHttpClientFactory httpFactory,
    string cacheDirectory,
    ILogger<GameImageAssets> logger) : IImageAssets, IDisposable
{
    public const string HttpClientName = "images";
    private const long MemoryLimit = 48 * 1024 * 1024;

    private readonly MemoryCache _memory = new(new MemoryCacheOptions { SizeLimit = MemoryLimit });

    public async Task<byte[]?> GetAsync(string url, CancellationToken ct = default)
    {
        if (_memory.TryGetValue(url, out byte[]? cached))
            return cached;

        var path = Path.Combine(cacheDirectory, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(url))));
        try
        {
            if (File.Exists(path))
            {
                var stored = await File.ReadAllBytesAsync(path, ct);
                if (IsImage(stored))
                    return Remember(url, stored);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogDebug("Cache d'images illisible : {Error}", ex.Message);
        }

        byte[] bytes;
        try
        {
            using var http = httpFactory.CreateClient(HttpClientName);
            bytes = await http.GetByteArrayAsync(url, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogDebug("Image indisponible ({Url}) : {Error}", url, ex.Message);
            return null;
        }
        // Un portail captif répond 200 avec une page : rien à garder.
        if (!IsImage(bytes))
            return null;

        await SaveAsync(path, bytes);
        return Remember(url, bytes);
    }

    public void Dispose() => _memory.Dispose();

    private byte[] Remember(string url, byte[] bytes)
    {
        _memory.Set(url, bytes, new MemoryCacheEntryOptions { Size = bytes.Length });
        return bytes;
    }

    private async Task SaveAsync(string path, byte[] bytes)
    {
        // Écriture puis renommage : un arrêt brutal ne laisse pas d'image tronquée.
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(cacheDirectory);
            await File.WriteAllBytesAsync(temporary, bytes, CancellationToken.None);
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogDebug("Cache d'images non écrit : {Error}", ex.Message);
            try
            {
                File.Delete(temporary);
            }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
            {
                // Rien à faire de plus : le fichier temporaire sera ignoré.
            }
        }
    }

    private static bool IsImage(byte[] bytes) =>
        bytes.Length > 8 && (bytes is [0x89, (byte)'P', (byte)'N', (byte)'G', ..] or [0xFF, 0xD8, 0xFF, ..]);
}
