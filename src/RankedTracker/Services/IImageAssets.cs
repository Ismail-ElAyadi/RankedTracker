namespace RankedTracker.Services;

public interface IImageAssets
{
    /// <summary>Octets d'une image PNG ou JPEG ; null si indisponible. Ne lève pas, sauf annulation.</summary>
    Task<byte[]?> GetAsync(string url, CancellationToken ct = default);
}
