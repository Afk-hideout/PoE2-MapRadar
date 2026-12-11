namespace Poe2Map;

/// <summary>
///     Alanin cikislarini zemin karolarindan cikarir ve bellekteki kapi varliklariyla birlestirir.
///
///     16.09.2026 Infested Barrens olcumu: alana girildiginde kapi varliklarindan sadece
///     girilen kapi bellekteydi. Karolar ise 15 bin birim uzaktaki cikisi bile veriyordu:
///     Chimeral Wetlands, Jungle Ruins, Larva Hollow - 19 ms'de.
///
///     Iki kaynak:
///       - Radar'in onemli karo listesi (important_tgt_files.txt; exe'nin yaninda yoksa 12.12.2026'dan
///         beri Gordin'in GameHelper2 deposundan indiriliyor, bkz. ExitListFeed): kapinin kesin alt
///         karosu ve gittigi yerin adi. Listede cikis olmayan yerler de var (odul veren
///         noktalar, boss arenalari); parantezli adlar ve yolunda arena/boss gecenler eleniyor.
///       - Genel kural: yolunda transition/entrance/stairs gecen karolar. Listede olmayan
///         alanlarda da calisiyor; kapinin hangi alt karoda oldugu bilinmedigi icin metakaronun
///         ortasi aliniyor.
///
///     Kapi varligi yaklasinca bellege yukleniyor; o zaman karo tahmininin yerine kapinin
///     kesin konumu kullaniliyor.
/// </summary>
internal static class TileExits
{
    /// <summary>
    ///     Bir cikis hedefi. Generic = sadece "yolunda entrance/transition/stairs geciyor" kuraliyla
    ///     bulundu: adi ham karo dosya adi (dungeon_EntranceThinCap_v02_01 gibi), gercek bir kapi
    ///     oldugu belli degil. Cizilmez (ne yol, ne isaret, ne etiket - bkz. Drawable); yakininda
    ///     gercek bir kapi varligi cikarsa varligin adini alip cizilir (WithEntities).
    /// </summary>
    internal readonly record struct Target(string Key, string Name, float X, float Y, bool Generic = false);

    private const float MergeDistance = 1000f;
    private const float EntitySnapDistance = 900f;

    private static Dictionary<string, string>? radarList;

    internal static List<Target> FromTiles(List<TileReader.Tile> tiles)
    {
        var radar = RadarList;
        var targets = new List<Target>();
        var namedPaths = new HashSet<string>(StringComparer.Ordinal);

        foreach (var tile in tiles)
        {
            if (!radar.TryGetValue(tile.Key, out var name) || !LooksLikeExit(tile.Path, name)) { continue; }

            var (x, y) = TileReader.Center(tile);
            targets.Add(new Target($"karo:{tile.Key}@{tile.TileX},{tile.TileY}", name.Trim(), x, y));
            namedPaths.Add(tile.Path);
        }

        foreach (var group in tiles.Where(t => IsGenericExit(t.Path) && !namedPaths.Contains(t.Path)).GroupBy(t => t.Path))
        {
            foreach (var cluster in Clusters(group.ToList()))
            {
                var x = cluster.Average(t => TileReader.Center(t).X);
                var y = cluster.Average(t => TileReader.Center(t).Y);
                targets.Add(new Target($"karo:{group.Key}@{cluster[0].TileX},{cluster[0].TileY}", PrettyName(group.Key), x, y, Generic: true));
            }
        }

        // Ayni kapiya ait yakin girisleri tekillestir (listede ayni kapi icin iki alt karo olabiliyor).
        var merged = new List<Target>();
        foreach (var t in targets)
        {
            if (merged.Any(m => Distance(m.X, m.Y, t.X, t.Y) < MergeDistance)) { continue; }
            merged.Add(t);
        }

        return merged;
    }

    /// <summary>Bellekteki kapi varliklari: yakin bir karo cikisi varsa onun konumunu duzeltir, yoksa ekler.</summary>
    internal static List<Target> WithEntities(List<Target> fromTiles, List<ExitFinder.Exit> entities)
    {
        var result = new List<Target>(fromTiles);

        foreach (var e in entities)
        {
            var nearest = -1;
            var best = EntitySnapDistance;
            for (var i = 0; i < result.Count; i++)
            {
                var d = Distance(result[i].X, result[i].Y, e.X, e.Y);
                if (d < best) { best = d; nearest = i; }
            }

            if (nearest >= 0)
            {
                // Listedeki ad oldugu gibi kalir. Sadece karo tahmini olan (genel) hedef gercek bir
                // kapi varligiyla dogrulandiysa varligin adini alir ve etiketi gorunur olur.
                var t = result[nearest];
                result[nearest] = t.Generic
                    ? t with { X = e.X, Y = e.Y, Name = e.Name, Generic = false }
                    : t with { X = e.X, Y = e.Y };
            }
            else
            {
                result.Add(new Target($"varlik:{e.Id}", e.Name, e.X, e.Y));
            }
        }

        return result;
    }

    /// <summary>
    ///     Gercekten cizilecek cikislar: kapi varligi dogrulamamis tahminler (Generic) atilir.
    ///     Bunlar cogunlukla kapi olmayan karolar (dungeon_Entrance... kapak karolari); yol ve
    ///     isaretleri sadece ekran kirliligiydi. Bedeli: Radar listesinde olmayan bir alanda
    ///     gercek bir kapi, yaklasip kapi varligi belirene kadar cizilmez.
    /// </summary>
    internal static List<Target> Drawable(List<Target> targets) => targets.Where(t => !t.Generic).ToList();

    /// <summary>Yuklenen Radar listesindeki anahtar sayisi (0 = liste yok); gunluge yaziliyor.</summary>
    internal static int RadarListCount => RadarList.Count;

    private static bool IsGenericExit(string path) =>
        path.Contains("transition", StringComparison.OrdinalIgnoreCase) ||
        path.Contains("entrance", StringComparison.OrdinalIgnoreCase) ||
        path.Contains("stairs", StringComparison.OrdinalIgnoreCase);

    private static bool LooksLikeExit(string path, string name) =>
        IsGenericExit(path) ||
        (!name.Contains('(') &&
         !path.Contains("arena", StringComparison.OrdinalIgnoreCase) &&
         !path.Contains("boss", StringComparison.OrdinalIgnoreCase));

    /// <summary>Ayni dosyanin karolarini komsuluga gore ayri kapilara bolur (bir alanda iki kez gecebilir).</summary>
    private static List<List<TileReader.Tile>> Clusters(List<TileReader.Tile> tiles)
    {
        var clusters = new List<List<TileReader.Tile>>();
        var left = new List<TileReader.Tile>(tiles);

        while (left.Count > 0)
        {
            var cluster = new List<TileReader.Tile> { left[0] };
            left.RemoveAt(0);

            for (var i = 0; i < cluster.Count; i++)
            {
                for (var j = left.Count - 1; j >= 0; j--)
                {
                    if (Math.Abs(left[j].TileX - cluster[i].TileX) <= 1 && Math.Abs(left[j].TileY - cluster[i].TileY) <= 1)
                    {
                        cluster.Add(left[j]);
                        left.RemoveAt(j);
                    }
                }
            }

            clusters.Add(cluster);
        }

        return clusters;
    }

    /// <summary>".../JungleDepths_to_ChimeralWetlands.tdt" -> "JungleDepths_to_ChimeralWetlands".</summary>
    private static string PrettyName(string path)
    {
        var name = path[(path.LastIndexOf('/') + 1)..];
        var dot = name.LastIndexOf('.');
        return dot > 0 ? name[..dot] : name;
    }

    private static float Distance(float ax, float ay, float bx, float by) =>
        MathF.Sqrt(((ax - bx) * (ax - bx)) + ((ay - by) * (ay - by)));

    /// <summary>Kullanicinin exe'nin yanina koydugu liste; varsa indirilen kopyanin onune gecer.</summary>
    internal static string LocalListPath => Path.Combine(AppContext.BaseDirectory, "important_tgt_files.txt");

    /// <summary>Radar'in GameHelper2 deposundan indirdigi kopya (MapOverlay\ExitListFeed.cs).</summary>
    internal static string CachePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "poe2-map", "important_tgt_files.txt");

    private static int listGeneration;

    /// <summary>Liste her yenilendiginde artar; overlay o an ki alanin karolarini yeni listeyle yeniden esler.</summary>
    internal static int ListGeneration => Volatile.Read(ref listGeneration);

    /// <summary>Yeni kopya indirildi: bir sonraki okuma dosyadan yeniden yuklesin.</summary>
    internal static void ReloadRadarList()
    {
        Interlocked.Increment(ref listGeneration);
        Volatile.Write(ref radarList, null);
    }

    /// <summary>{ alan: { karo anahtari: ad } } -> { karo anahtari: ad }. Bozuk metinde istisna.</summary>
    internal static Dictionary<string, string> ParseList(string text)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        using var json = System.Text.Json.JsonDocument.Parse(text);
        foreach (var area in json.RootElement.EnumerateObject())
        {
            foreach (var tile in area.Value.EnumerateObject())
            {
                map[tile.Name] = tile.Value.GetString() ?? "";
            }
        }

        return map;
    }

    /// <summary>
    ///     Radar'in listesi: { alan: { karo anahtari: ad } }. Alan ayrimi atlaniyor: anahtarlar
    ///     karo yoluyla birlikte zaten alana ozgu. Once exe'nin yanindaki dosya, yoksa indirilen kopya;
    ///     ikisi de yoksa sadece genel kural calisir.
    /// </summary>
    private static Dictionary<string, string> RadarList
    {
        get
        {
            if (Volatile.Read(ref radarList) is { } loaded) { return loaded; }

            // Okurken yeni kopya inerse eski okumayi saklama; bir sonraki cagri yenisini yukler.
            var generation = ListGeneration;
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            try
            {
                var file = File.Exists(LocalListPath) ? LocalListPath : CachePath;
                if (File.Exists(file)) { map = ParseList(File.ReadAllText(file)); }
            }
            catch
            {
                // Bozuk liste haritayi durdurmasin; genel kural yine calisir.
            }

            if (generation == ListGeneration) { Volatile.Write(ref radarList, map); }
            return map;
        }
    }
}
