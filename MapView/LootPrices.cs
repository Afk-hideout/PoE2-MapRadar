using System.Net.Http;
using System.Text.Json;

namespace Poe2Map;

/// <summary>
///     Yerdeki esya fiyatlari: poe.ninja PoE2 ekonomi API'si (06.12.2026 tarayicidan dogrulandi).
///
///         /poe2/api/data/index-state                                             lig listesi (economyLeagues[].name)
///         /poe2/api/economy/exchange/current/overview?league=L&amp;type=T            lines[].primaryValue (Divine cinsinden),
///                                                                                items[].name, core.rates (1 Divine = N exalted / chaos)
///
///     Sadece fiyat listesi iniyor: bu istemci hicbir kisisel veri gondermiyor. Liste yarim saatte bir yenilenir;
///     indirme basarisiz olursa eski liste kalir. Birim cevirisi: PerDivine("chaos") = 1 Divine kac chaos eder.
/// </summary>
internal static class LootPrices
{
    private static readonly string[] Types =
    {
        "Currency", "Fragments", "Runes", "Essences", "SoulCores", "Ritual", "Expedition", "Abyss",
        "UncutGems", "LineageSupportGems", "Delirium", "Breach", "Idols", "Verisium",
    };

    /// <summary>Unique'ler baska adreste: /poe2/api/economy/stash/current/item/overview?type=T (lines[].name, baseType, primaryValue Divine).</summary>
    private static readonly string[] UniqueTypes = { "UniqueWeapons", "UniqueArmours", "UniqueAccessories", "UniqueFlasks", "UniqueCharms", "UniqueJewels", "UniqueTablets" };

    private static Dictionary<string, double> uniquePrices = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    ///     "resim dosyasi|taban" -> (poe.ninja adi, Divine). Yerdeki unique'in adi bellekte yok, sadece resim yolu var;
    ///     resim adi cogu zaman gercek ad degil (13.12.2026: 544 unique'in 233'unde tutmadi - Kalandra's Touch =
    ///     MirrorRing, Xoph's Blood = XophsBlood). poe.ninja her satirda ayni resmin adresini veriyor (icon).
    /// </summary>
    private static Dictionary<string, (string Name, double Divine)> uniquesByArt = new(StringComparer.OrdinalIgnoreCase);

    private static readonly HttpClient Http = CreateClient();
    private static readonly object Gate = new();
    private static Dictionary<string, double> prices = new(StringComparer.OrdinalIgnoreCase);
    private static double exaltedPerDivine;
    private static double chaosPerDivine;
    private static System.Threading.Timer? timer;
    private static string league = "";

    /// <summary>Son indirmenin durumu (ayar penceresinde gosteriliyor).</summary>
    internal static string Status { get; private set; } = "Prices not loaded yet";

    /// <summary>poe.ninja'nin bildirdigi ligler; LoadLeagues sonrasi dolar.</summary>
    internal static string[] Leagues { get; private set; } = Array.Empty<string>();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20), BaseAddress = new Uri("https://poe.ninja/") };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; MapRadar)");
        return client;
    }

    /// <summary>Lig degistiyse fiyat listesini hemen indirir, sonra yarim saatte bir yeniler.</summary>
    internal static void SetLeague(string name)
    {
        name = name.Trim();
        if (name.Length == 0) { return; }

        lock (Gate)
        {
            if (name == league && timer is not null) { return; }
            league = name;
            timer?.Dispose();
            timer = new System.Threading.Timer(_ => Refresh(name), null, 0, 30 * 60 * 1000);
        }
    }

    internal static void LoadLeagues()
    {
        Task.Run(() =>
        {
            try
            {
                FetchLeagues();
            }
            catch (Exception ex)
            {
                CrashLog.Write("loot lig listesi", ex);
            }
        });
    }

    private static void FetchLeagues()
    {
        using var doc = JsonDocument.Parse(Http.GetStringAsync("poe2/api/data/index-state").GetAwaiter().GetResult());
        Leagues = doc.RootElement.GetProperty("economyLeagues").EnumerateArray()
            .Select(l => l.GetProperty("name").GetString() ?? "")
            .Where(n => n.Length > 0 && !n.StartsWith("SSF ", StringComparison.Ordinal) && !n.Contains("SSF", StringComparison.Ordinal))
            .ToArray();
    }

    /// <summary>
    ///     Kayitli lig poe.ninja'nin guncel liglerinde yoksa guncel challenge ligine gecer. 22.12.2026: ayar dosyasi
    ///     eski "Runes of Aldur" ligine donmustu; poe.ninja onu yalniz eski ligler arasinda tutuyor ve fiyatlar gelmiyordu.
    /// </summary>
    private static string ResolveLeague(string name)
    {
        try
        {
            if (Leagues.Length == 0) { FetchLeagues(); }
        }
        catch (Exception ex)
        {
            CrashLog.Write("loot lig listesi", ex);
            return name;
        }

        if (Leagues.Length == 0 || Leagues.Contains(name, StringComparer.OrdinalIgnoreCase)) { return name; }

        var pick = Leagues.FirstOrDefault(l => !l.Contains("Standard", StringComparison.OrdinalIgnoreCase) &&
                                               !l.Contains("Hardcore", StringComparison.OrdinalIgnoreCase) &&
                                               !l.StartsWith("HC ", StringComparison.OrdinalIgnoreCase) &&
                                               !l.Contains("Early Access", StringComparison.OrdinalIgnoreCase));
        if (pick is null) { return name; }

        CrashLog.Write($"loot ligi \"{name}\" poe.ninja'da guncel degil, \"{pick}\" kullaniliyor", null);
        lock (Gate) { league = pick; }
        return pick;
    }

    /// <summary>Esyanin fiyati (Divine). Listede yoksa null.</summary>
    internal static double? Divine(string name) => prices.TryGetValue(name, out var v) ? v : null;

    /// <summary>
    ///     Unique'in fiyati (Divine). Ayni ad birden cok tabanda olabiliyor ("Runemastered ..." varyanti): tabani tam
    ///     eslesen alinir, yoksa o adin en dusuk fiyati.
    /// </summary>
    internal static double? UniqueDivine(string name, string baseType)
    {
        var map = uniquePrices;
        if (map.TryGetValue($"{name}|{baseType}", out var exact)) { return exact; }

        var prefix = name + "|";
        double? lowest = null;
        foreach (var (key, value) in map)
        {
            if (key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && (lowest is null || value < lowest)) { lowest = value; }
        }

        return lowest;
    }

    /// <summary>
    ///     Unique'in gercek adi ve fiyati, yerdeki esyanin resim dosyasindan ("MirrorRing"): tabani tam eslesen,
    ///     yoksa o resmin en dusuk fiyatli kaydi. poe.ninja'da yoksa null.
    /// </summary>
    internal static (string Name, double Divine)? UniqueByArt(string art, string baseType)
    {
        var map = uniquesByArt;
        if (map.TryGetValue($"{art}|{baseType}", out var exact)) { return exact; }

        var prefix = art + "|";
        (string Name, double Divine)? lowest = null;
        foreach (var (key, value) in map)
        {
            if (key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && (lowest is null || value.Divine < lowest.Value.Divine)) { lowest = value; }
        }

        return lowest;
    }

    /// <summary>".../Uniques/MirrorRing.png" ya da ".../Uniques/MirrorRing.dds" -> "MirrorRing" (adres kodlamasi cozulur).</summary>
    internal static string ArtFile(string path)
    {
        var file = path[(path.LastIndexOfAny(['/', '\\']) + 1)..];
        var dot = file.LastIndexOf('.');
        if (dot > 0) { file = file[..dot]; }
        return Uri.UnescapeDataString(file);
    }

    /// <summary>Fiyat listesindeki unique adlari (izleme kutusunun otomatik tamamlamasi icin).</summary>
    internal static string[] UniqueNames() =>
        uniquePrices.Keys.Select(k => k[..k.IndexOf('|')]).Distinct(StringComparer.OrdinalIgnoreCase).Order().ToArray();

    /// <summary>1 Divine kac birim: divine 1, chaos / exalted kur.</summary>
    internal static double PerDivine(string unit) => unit switch
    {
        "chaos" => chaosPerDivine > 0 ? chaosPerDivine : 1,
        "exalted" => exaltedPerDivine > 0 ? exaltedPerDivine : 1,
        _ => 1,
    };

    private static void Refresh(string name)
    {
        name = ResolveLeague(name);
        var fresh = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        double exalted = 0, chaos = 0;
        var failed = 0;

        foreach (var type in Types)
        {
            try
            {
                var url = $"poe2/api/economy/exchange/current/overview?league={Uri.EscapeDataString(name)}&type={type}";
                using var doc = JsonDocument.Parse(Http.GetStringAsync(url).GetAwaiter().GetResult());
                var root = doc.RootElement;

                var names = new Dictionary<string, string>();
                if (root.TryGetProperty("items", out var items))
                {
                    foreach (var item in items.EnumerateArray())
                    {
                        names[item.GetProperty("id").GetString() ?? ""] = item.GetProperty("name").GetString() ?? "";
                    }
                }

                if (root.TryGetProperty("core", out var core) && core.TryGetProperty("rates", out var rates))
                {
                    if (rates.TryGetProperty("exalted", out var e) && e.GetDouble() > 0) { exalted = e.GetDouble(); }
                    if (rates.TryGetProperty("chaos", out var c) && c.GetDouble() > 0) { chaos = c.GetDouble(); }
                }

                foreach (var line in root.GetProperty("lines").EnumerateArray())
                {
                    var id = line.GetProperty("id").GetString() ?? "";
                    if (names.TryGetValue(id, out var itemName) && itemName.Length > 0 && line.TryGetProperty("primaryValue", out var value))
                    {
                        fresh[itemName] = value.GetDouble();
                    }
                }
            }
            catch (Exception ex)
            {
                failed++;
                CrashLog.Write($"loot fiyat {type}", ex);
            }
        }

        // Precursor tabletler: stash adresinde, nadirlige (variant) gore ayri fiyat. Anahtar "Ritual Tablet|Rare".
        try
        {
            var url = $"poe2/api/economy/stash/current/item/overview?league={Uri.EscapeDataString(name)}&type=PrecursorTablets";
            using var doc = JsonDocument.Parse(Http.GetStringAsync(url).GetAwaiter().GetResult());
            foreach (var line in doc.RootElement.GetProperty("lines").EnumerateArray())
            {
                if (line.TryGetProperty("name", out var n) && line.TryGetProperty("variant", out var v) &&
                    line.TryGetProperty("primaryValue", out var value) && n.GetString() is { Length: > 0 } tabletName)
                {
                    fresh[$"{tabletName}|{v.GetString()}"] = value.GetDouble();
                }
            }
        }
        catch (Exception ex)
        {
            failed++;
            CrashLog.Write("loot tablet fiyat", ex);
        }

        var freshUniques = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var freshByArt = new Dictionary<string, (string Name, double Divine)>(StringComparer.OrdinalIgnoreCase);
        foreach (var type in UniqueTypes)
        {
            try
            {
                var url = $"poe2/api/economy/stash/current/item/overview?league={Uri.EscapeDataString(name)}&type={type}";
                using var doc = JsonDocument.Parse(Http.GetStringAsync(url).GetAwaiter().GetResult());
                foreach (var line in doc.RootElement.GetProperty("lines").EnumerateArray())
                {
                    if (line.TryGetProperty("name", out var n) && line.TryGetProperty("baseType", out var b) &&
                        line.TryGetProperty("primaryValue", out var value) && n.GetString() is { Length: > 0 } uniqueName)
                    {
                        freshUniques[$"{uniqueName}|{b.GetString()}"] = value.GetDouble();

                        // Ayni resim ve tabanda birden cok satir (varyant) varsa en dusuk fiyat kalir.
                        if (line.TryGetProperty("icon", out var icon) && Uri.TryCreate(icon.GetString(), UriKind.Absolute, out var iconUri))
                        {
                            var key = $"{ArtFile(iconUri.AbsolutePath)}|{b.GetString()}";
                            if (!freshByArt.TryGetValue(key, out var old) || value.GetDouble() < old.Divine)
                            {
                                freshByArt[key] = (uniqueName, value.GetDouble());
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                failed++;
                CrashLog.Write($"loot unique fiyat {type}", ex);
            }
        }

        // Divine, Exalted ve Chaos'un kendi fiyatlari kurdan: listede "line" olarak gelmeyebiliyor.
        fresh["Divine Orb"] = 1;
        if (exalted > 0) { fresh["Exalted Orb"] = 1 / exalted; }
        if (chaos > 0) { fresh["Chaos Orb"] = 1 / chaos; }

        if (fresh.Count <= 3)
        {
            Status = $"Could not load prices for \"{name}\" ({failed} of {Types.Length} lists failed)";
            return;
        }

        lock (Gate)
        {
            prices = fresh;
            if (freshUniques.Count > 0) { uniquePrices = freshUniques; }
            if (freshByArt.Count > 0) { uniquesByArt = freshByArt; }
            exaltedPerDivine = exalted;
            chaosPerDivine = chaos;
        }

        Status = $"{fresh.Count} prices + {freshUniques.Count} uniques for \"{name}\", updated {DateTime.Now:HH:mm}";
        CrashLog.Write($"loot fiyatlari: {Status}  1 divine = {chaos:0.##} chaos = {exalted:0.##} exalted, resimle eslesen unique {freshByArt.Count}", null);
    }
}
