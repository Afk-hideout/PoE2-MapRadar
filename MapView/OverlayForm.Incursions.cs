namespace Poe2Map;

/// <summary>
///     Incursion yerleri. Karsilasmanin varliklari (kaide IncursionPedestalEncounter, simge IncursionArchitectUpgrade;
///     Alva) yalniz oyuncu ~2300 birim yaklasinca geliyor, ama yeri harita karolarinda bastan belli: her karsilasma
///     Metadata/Terrain/Leagues/Incursion/Tiles/Features/Waygates/WaygateDevice*.tdt'nin 3x3 karoluk bir bloguna
///     oturuyor; karonun adi haritanin karo setine gore degisiyor (13.12.2026: MapDeforestation ve MapGreenhouse
///     WaygateDeviceBase, MapWillow WaygateDeviceVillage; her haritada uc blok, kaide blok merkezinden 100 birim uzakta,
///     bitince simgesi IncursionEncounterComplete). Bloklar alan basina bir kez karolardan okunuyor ve merkezleri
///     "Incursion" diye ciziliyor. Yakindaki kaidenin kendi isareti cizilirken yer ayrica cizilmiyor; kaide bitmis
///     gorunurse yer silinip bir daha cizilmiyor. Bitmis yerler harita ornegine gore (GameLog.Instance: kimlik + tohum)
///     saklaniyor: portalla ayni haritaya donulunce kaide uzaktayken okunamiyor ama yer yine cizilmesin. Liste radar
///     yeniden acilinca da kalsin diye %LOCALAPPDATA%\poe2-map\incursion-bitti.txt dosyasinda (son 30 harita).
/// </summary>
internal sealed partial class OverlayForm
{
    private const string IncursionTile = "/Leagues/Incursion/Tiles/Features/Waygates/WaygateDevice";
    private const string IncursionPedestalPath = "/LeagueIncursionNew/IncursionPedestalEncounter";
    private const string IncursionSiteIcon = "IncursionWaygate";

    // Kaide ile blok merkezinin eslesme uzakligi (dunya birimi); goruldugu kadariyla 100.
    private const float IncursionPairDistance = 800f;

    private const int DoneFileInstances = 30;

    private static readonly string DoneFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "poe2-map", "incursion-bitti.txt");

    // Harita ornegi -> bitmis yer merkezleri; DoneOrder eklenme sirasi (dosyaya son DoneFileInstances yaziliyor).
    private static readonly Dictionary<string, HashSet<(int X, int Y)>> DoneByInstance = new();
    private static readonly List<string> DoneOrder = new();
    private static bool doneLoaded;

    private (float X, float Y)[]? incursionSites;
    private HashSet<(int X, int Y)> doneSites = new();
    private string? doneInstance;
    private (float X, float Y, string Id, string Label)[] mechanicSpots = Array.Empty<(float, float, string, string)>();

    private void ResetIncursionSites()
    {
        this.incursionSites = null;
        this.doneSites = new();
        this.doneInstance = null;
        this.mechanicSpots = Array.Empty<(float, float, string, string)>();
    }

    /// <summary>Cizilecek Incursion yerleri; karolar henuz okunamadiysa bos (sonraki turda yeniden denenir).</summary>
    private (float X, float Y, string Id, string Label)[] IncursionSpots(
        IntPtr h,
        ulong area,
        List<(ulong Render, string? Id)> pedestals,
        Dictionary<ulong, (string Id, string Label)> found,
        HashSet<string> seen,
        Func<string, bool> enabled)
    {
        this.incursionSites ??= ReadIncursionSites(h, area);
        var sites = this.incursionSites;
        if (sites is null || sites.Length == 0) { return Array.Empty<(float, float, string, string)>(); }

        seen.Add(IncursionSiteIcon);
        if (!enabled(IncursionSiteIcon)) { return Array.Empty<(float, float, string, string)>(); }

        if (GameLog.Instance is { } instance && instance != this.doneInstance)
        {
            this.doneInstance = instance;
            lock (DoneByInstance)
            {
                LoadDone();
                if (!DoneByInstance.TryGetValue(instance, out var done))
                {
                    DoneByInstance[instance] = done = new();
                    DoneOrder.Add(instance);
                }

                this.doneSites = done;
            }
        }

        var spots = new List<(float X, float Y, string Id, string Label)>();
        for (var i = 0; i < sites.Length; i++)
        {
            var site = sites[i];
            var key = ((int)MathF.Round(site.X), (int)MathF.Round(site.Y));
            if (this.doneSites.Contains(key)) { continue; }

            var near = pedestals.Where(p => ReadGround(h, p.Render) is { } g &&
                                            Math.Abs(g.X - site.X) < IncursionPairDistance &&
                                            Math.Abs(g.Y - site.Y) < IncursionPairDistance).ToList();
            if (near.Any(p => p.Id is { } id && MechanicIcons.LooksUsed(id)))
            {
                lock (DoneByInstance)
                {
                    this.doneSites.Add(key);
                    SaveDone();
                }
                CrashLog.Write($"incursion yeri bitti: ({site.X:F0}, {site.Y:F0}) simge {string.Join(", ", near.Select(p => p.Id ?? "gizli"))}", null);
                continue;
            }

            if (near.Any(p => found.ContainsKey(p.Render))) { continue; }
            spots.Add((site.X, site.Y, IncursionSiteIcon, MechanicIcons.Label(IncursionSiteIcon)));
        }

        return spots.ToArray();
    }

    /// <summary>Bitmis yerler dosyasini bir kez okur. Satir: "ornek\tx,y;x,y". DoneByInstance kilidi altinda cagrilir.</summary>
    private static void LoadDone()
    {
        if (doneLoaded) { return; }
        doneLoaded = true;

        try
        {
            if (!File.Exists(DoneFile)) { return; }

            foreach (var line in File.ReadAllLines(DoneFile))
            {
                var parts = line.Split('\t');
                if (parts.Length != 2 || DoneByInstance.ContainsKey(parts[0])) { continue; }

                var set = new HashSet<(int X, int Y)>();
                foreach (var xy in parts[1].Split(';', StringSplitOptions.RemoveEmptyEntries))
                {
                    var p = xy.Split(',');
                    if (p.Length == 2 && int.TryParse(p[0], out var x) && int.TryParse(p[1], out var y)) { set.Add((x, y)); }
                }

                DoneByInstance[parts[0]] = set;
                DoneOrder.Add(parts[0]);
            }
        }
        catch (Exception ex)
        {
            CrashLog.Write("incursion-bitti.txt okunamadi", ex);
        }
    }

    /// <summary>Son DoneFileInstances haritanin bitmis yerlerini yazar. DoneByInstance kilidi altinda cagrilir.</summary>
    private static void SaveDone()
    {
        try
        {
            var lines = DoneOrder
                .Skip(Math.Max(0, DoneOrder.Count - DoneFileInstances))
                .Where(i => DoneByInstance.TryGetValue(i, out var set) && set.Count > 0)
                .Select(i => $"{i}\t{string.Join(";", DoneByInstance[i].Select(p => $"{p.X},{p.Y}"))}");
            Directory.CreateDirectory(Path.GetDirectoryName(DoneFile)!);
            File.WriteAllLines(DoneFile, lines);
        }
        catch (Exception ex)
        {
            CrashLog.Write("incursion-bitti.txt yazilamadi", ex);
        }
    }

    /// <summary>
    ///     WaygateDevice* karolarini bitisik (8 komsu) bloklara ayirir; her blogun merkezi bir yer. Zemin ya da karo
    ///     listesi henuz okunamadiysa null.
    /// </summary>
    private static (float X, float Y)[]? ReadIncursionSites(IntPtr h, ulong area)
    {
        if (TerrainFinder.TryReadAt(h, area + AreaLayout.Terrain) is not { } terrain) { return null; }

        var tiles = TileReader.Read(h, terrain);
        if (tiles.Count == 0) { return null; }

        var waygate = tiles.Where(t => t.Path.Contains(IncursionTile, StringComparison.Ordinal)).ToList();
        var left = waygate.Select(t => (t.TileX, t.TileY)).ToHashSet();
        var sites = new List<(float X, float Y)>();
        foreach (var start in waygate)
        {
            if (!left.Remove((start.TileX, start.TileY))) { continue; }

            var block = new List<TileReader.Tile> { start };
            var queue = new Queue<TileReader.Tile>();
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                var at = queue.Dequeue();
                foreach (var next in waygate)
                {
                    if (Math.Abs(next.TileX - at.TileX) > 1 || Math.Abs(next.TileY - at.TileY) > 1 ||
                        !left.Remove((next.TileX, next.TileY))) { continue; }

                    block.Add(next);
                    queue.Enqueue(next);
                }
            }

            var centers = block.Select(TileReader.Center).ToList();
            sites.Add((centers.Average(c => c.X), centers.Average(c => c.Y)));
        }

        CrashLog.Write($"incursion yerleri: {sites.Count}  {string.Join("; ", sites.Select(s => $"({s.X:F0}, {s.Y:F0})"))}", null);
        return sites.ToArray();
    }
}
