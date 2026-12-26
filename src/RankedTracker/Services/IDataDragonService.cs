namespace RankedTracker.Services;

/// <summary>Noms et icônes du jeu. Ne lève jamais : sans données, on se rabat sur ce que donne le match.</summary>
public interface IDataDragonService
{
    Task RefreshAsync(CancellationToken ct = default);

    string ChampionName(int championId, string fallback);
    string? ChampionIconUrl(int championId);
    string ItemName(int itemId);
    string RuneName(int runeId);
    string StyleName(int styleId);
    string? ProfileIconUrl(int profileIconId);
}
