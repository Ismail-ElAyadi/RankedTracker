using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RankedTracker.Configuration;

namespace RankedTracker.Services;

public sealed class DataDragonService(
    IHttpClientFactory httpFactory,
    IOptions<TrackingOptions> options,
    ILogger<DataDragonService> logger) : IDataDragonService
{
    public const string HttpClientName = "datadragon";
    private const string Root = "https://ddragon.leagueoflegends.com";

    private volatile Catalog _catalog = Catalog.Empty;

    public async Task RefreshAsync(CancellationToken ct = default)
    {
        try
        {
            var http = httpFactory.CreateClient(HttpClientName);
            using var versions = await GetJsonAsync(http, $"{Root}/api/versions.json", ct);
            var version = versions.RootElement[0].GetString()!;
            var data = $"{Root}/cdn/{version}/data/{Uri.EscapeDataString(options.Value.DataDragonLocale)}";

            var champions = new Dictionary<int, (string Name, string Image)>();
            using (var document = await GetJsonAsync(http, $"{data}/champion.json", ct))
            {
                foreach (var champion in document.RootElement.GetProperty("data").EnumerateObject())
                {
                    var value = champion.Value;
                    champions[int.Parse(value.GetProperty("key").GetString()!, CultureInfo.InvariantCulture)] =
                        (value.GetProperty("name").GetString()!, value.GetProperty("image").GetProperty("full").GetString()!);
                }
            }

            var items = new Dictionary<int, string>();
            using (var document = await GetJsonAsync(http, $"{data}/item.json", ct))
            {
                foreach (var item in document.RootElement.GetProperty("data").EnumerateObject())
                {
                    if (int.TryParse(item.Name, CultureInfo.InvariantCulture, out var id))
                        items[id] = item.Value.GetProperty("name").GetString()!;
                }
            }

            var runes = new Dictionary<int, string>();
            var styles = new Dictionary<int, string>();
            var icons = new Dictionary<int, string>();
            using (var document = await GetJsonAsync(http, $"{data}/runesReforged.json", ct))
            {
                foreach (var style in document.RootElement.EnumerateArray())
                {
                    var styleId = style.GetProperty("id").GetInt32();
                    styles[styleId] = style.GetProperty("name").GetString()!;
                    AddIcon(style, styleId);
                    foreach (var slot in style.GetProperty("slots").EnumerateArray())
                    foreach (var rune in slot.GetProperty("runes").EnumerateArray())
                    {
                        var runeId = rune.GetProperty("id").GetInt32();
                        runes[runeId] = rune.GetProperty("name").GetString()!;
                        AddIcon(rune, runeId);
                    }
                }
            }

            void AddIcon(JsonElement element, int id)
            {
                if (element.TryGetProperty("icon", out var icon) && icon.GetString() is { } path)
                    icons[id] = path;
            }

            // Les sorts ne servent qu'à l'image : leur absence ne doit pas priver le bot des noms.
            var spells = new Dictionary<int, string>();
            try
            {
                using var document = await GetJsonAsync(http, $"{data}/summoner.json", ct);
                foreach (var spell in document.RootElement.GetProperty("data").EnumerateObject())
                {
                    var value = spell.Value;
                    spells[int.Parse(value.GetProperty("key").GetString()!, CultureInfo.InvariantCulture)] =
                        value.GetProperty("image").GetProperty("full").GetString()!;
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning("Sorts d'invocateur indisponibles ({Error}).", ex.Message);
            }

            _catalog = new Catalog(version, champions, items, runes, styles, icons, spells);
            logger.LogInformation("Data Dragon {Version} chargé.", version);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("Data Dragon indisponible ({Error}) : noms de repli utilisés.", ex.Message);
        }
    }

    public string ChampionName(int championId, string fallback) =>
        _catalog.Champions.TryGetValue(championId, out var champion) ? champion.Name : fallback;

    public string? ChampionIconUrl(int championId)
    {
        var catalog = _catalog;
        return catalog.Champions.TryGetValue(championId, out var champion)
            ? $"{Root}/cdn/{catalog.Version}/img/champion/{champion.Image}"
            : null;
    }

    public string ItemName(int itemId) => _catalog.Items.GetValueOrDefault(itemId) ?? $"Item {itemId}";

    public string RuneName(int runeId) => _catalog.Runes.GetValueOrDefault(runeId) ?? $"Rune {runeId}";

    public string StyleName(int styleId) => _catalog.Styles.GetValueOrDefault(styleId) ?? $"Arbre {styleId}";

    public string? ProfileIconUrl(int profileIconId)
    {
        var catalog = _catalog;
        return catalog.Version is null ? null : $"{Root}/cdn/{catalog.Version}/img/profileicon/{profileIconId}.png";
    }

    public string? ItemIconUrl(int itemId)
    {
        var version = _catalog.Version;
        return version is null ? null : $"{Root}/cdn/{version}/img/item/{itemId}.png";
    }

    public string? SpellIconUrl(int spellId)
    {
        var catalog = _catalog;
        return catalog.Spells.TryGetValue(spellId, out var image)
            ? $"{Root}/cdn/{catalog.Version}/img/spell/{image}"
            : null;
    }

    public string? RuneIconUrl(int runeId) => IconUrl(runeId);

    public string? StyleIconUrl(int styleId) => IconUrl(styleId);

    public IReadOnlyList<string> ChampionSplashUrls(int championId)
    {
        if (!_catalog.Champions.TryGetValue(championId, out var champion))
            return [];
        var name = Path.GetFileNameWithoutExtension(champion.Image);
        return [$"{Root}/cdn/img/champion/centered/{name}_0.jpg", $"{Root}/cdn/img/champion/splash/{name}_0.jpg"];
    }

    private string? IconUrl(int id) =>
        _catalog.Icons.TryGetValue(id, out var path) ? $"{Root}/cdn/img/{path}" : null;

    private static async Task<JsonDocument> GetJsonAsync(HttpClient http, string url, CancellationToken ct)
    {
        await using var stream = await http.GetStreamAsync(url, ct);
        return await JsonDocument.ParseAsync(stream, cancellationToken: ct);
    }

    private sealed record Catalog(
        string? Version,
        IReadOnlyDictionary<int, (string Name, string Image)> Champions,
        IReadOnlyDictionary<int, string> Items,
        IReadOnlyDictionary<int, string> Runes,
        IReadOnlyDictionary<int, string> Styles,
        IReadOnlyDictionary<int, string> Icons,
        IReadOnlyDictionary<int, string> Spells)
    {
        public static Catalog Empty { get; } = new(null, new Dictionary<int, (string, string)>(),
            new Dictionary<int, string>(), new Dictionary<int, string>(), new Dictionary<int, string>(),
            new Dictionary<int, string>(), new Dictionary<int, string>());
    }
}
