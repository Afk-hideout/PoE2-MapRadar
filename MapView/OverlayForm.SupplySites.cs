namespace Poe2Map;

/// <summary>
///     Supply Chest yerleri haritaya girer girmez (18.12.2026, kullanici: "sandiklarin etrafindaki objeler genelde ayni").
///     Sandik varligi oyuncu ~2300 birim yaklasinca geliyor; yanindaki lig dekoru ise oyunun kendi olusturdugu bir istemci
///     varligi (kimlik >= 0xC0000000) ve haritanin butun dekorlariyla birlikte bellekte: yol
///     Metadata/MiscellaneousObjects/Doodad, modeli (Animated +0x288 -> +0x8 -> +0x8 wstring) ornegin
///     "Metadata/Terrain/Doodads/Leagues/Conquerors/Supplies/Act2/BonePits/Supplies_01.ao". MapAcademy'de sandiktan 117
///     birim uzaktaydi ve sandik gelmeden once okunuyordu. Bu dekorlar "Supply Chest" diye ciziliyor. Yakininda
///     (600 birim) sandik varligi yukluyken sandigin kendi isareti yeter; o sandik acilinca yer bu harita orneginde
///     (GameLog.Instance) bir daha cizilmiyor. Yalniz engelleyen "Doodad" okunuyor: dekorlarin cogu engellemeyen calilik.
///     Dekorun tile setine gore turleri var (oyunun belleginde 18.12): Supplies/Act1, Act2, Act2/BonePits,
///     Act2/Faridin/Supplies_Faridin_01, Act3, Act3/Carver/Supplies_Carver_01, supplies_karui_01, supplies_kedgebay_01,
///     supplies_vaalpast_01, supplies_goblin_01; bu yuzden yolda "/Conquerors/" ve dosya adi "supplies" ile basliyorsa
///     yeter.
///     Bazi haritalarda (Bluff, UrbanPark) kampin boyle bir dekoru yok: sandik "forced blank" karolardan olusan bir
///     blokta (cogu 3x3), cevresinde o bolgenin kendi esyalari (Bluff: Islands/Precursor makine ve moloz; UrbanPark:
///     kirik araba, kasalar, KedgeBay ivir zivirlari). Ayni tur bloklar baska seylere de yer acmis (Expedition kampi,
///     yalniz toprak yigini ya da harita bozulmasi olan bos bloklar), o yuzden bunlar kesin degil: Expedition dekoru
///     olmayan ve dolgudan baska en az iki engelleyen esyasi olan bloklar "Supply?" diye ciziliyor (kullanici istedi,
///     18.12; UrbanPark ve Wetlands'ta ayni kamp: wreckedWagon07, KedgeScatter53/67, villagescatter_5...). Oyuncu
///     1200 birim yaklasip 3 saniye icinde orada sandik gorulmezse ya da sandik acilinca blok bu harita orneginde siliniyor.
/// </summary>
internal sealed partial class OverlayForm
{
    private const string DoodadPath = "Metadata/MiscellaneousObjects/Doodad";
    private const string SupplyGuessLabel = "Supply?";
    private const uint ClientEntityId = 0xC0000000;
    private const float SupplySiteRadius = 600f;
    private const float SupplyGuessNear = 1200f;
    private const int SupplyDoneInstances = 50;

    // Acilan / bos cikan yerler harita ornegine gore (GameLog.Instance "MapForge|721033127"); radar yeniden acilinca da
    // kalsin diye dosyada (18.12: Forge'da acilan sandik radar yeniden baslayinca tekrar "Supply Chest" goruldu).
    private static readonly Dictionary<string, HashSet<(int X, int Y)>> SupplyDoneByInstance = new();
    private static readonly List<string> SupplyDoneOrder = new();
    private static readonly string SupplyDoneFile = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "poe2-map", "supply-acilan.txt");
    private static bool supplyDoneLoaded;

    // Hepsi mekanik turunda mechanicCache kilidiyle kullaniliyor.
    private readonly Dictionary<uint, (float X, float Y)> supplySites = new();
    private readonly List<(float X, float Y, bool Opened)> supplyChestsNow = new();
    private readonly List<(string Model, float X, float Y)> blockingDoodads = new();
    private readonly List<BlankBlock> blankBlocks = new();
    private ulong supplySitesArea;
    private bool blankBlocksRead;
    private DateTime blankBlocksLogAt = DateTime.MaxValue;

    private void ResetSupplySites()
    {
        lock (this.mechanicCache)
        {
            this.ClearSupplyArea();
            this.supplySitesArea = 0;
        }
    }

    private void ClearSupplyArea()
    {
        this.supplySites.Clear();
        this.supplyChestsNow.Clear();
        this.blockingDoodads.Clear();
        this.blankBlocks.Clear();
        this.blankBlocksRead = false;
        this.blankBlocksLogAt = DateTime.MaxValue;
    }

    /// <summary>Tur basinda (kilit icinde): alan degistiyse eski haritanin yerleri birakilir; karolar okunana dek denenir.</summary>
    private void SyncSupplyArea(IntPtr h, ulong area)
    {
        if (this.supplySitesArea != area)
        {
            this.ClearSupplyArea();
            this.supplySitesArea = area;
        }

        if (this.blankBlocksRead || TerrainFinder.TryReadAt(h, area + AreaLayout.Terrain) is not { } terrain) { return; }

        var tiles = TileReader.Read(h, terrain);
        if (tiles.Count == 0) { return; }

        this.blankBlocksRead = true;
        this.blankBlocksLogAt = DateTime.UtcNow.AddSeconds(8);
        var blank = tiles.Where(t => t.Path.Replace("_", "").Contains("forcedblank", StringComparison.OrdinalIgnoreCase))
            .Select(t => (t.TileX, t.TileY)).ToHashSet();
        var cell = PlayerChain.WorldPerCell * TileReader.CellsPerTile;
        while (blank.Count > 0)
        {
            var start = blank.First();
            blank.Remove(start);
            var block = new List<(int X, int Y)> { start };
            var queue = new Queue<(int X, int Y)>();
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                var (x, y) = queue.Dequeue();
                for (var dy = -1; dy <= 1; dy++)
                for (var dx = -1; dx <= 1; dx++)
                {
                    if (blank.Remove((x + dx, y + dy))) { block.Add((x + dx, y + dy)); queue.Enqueue((x + dx, y + dy)); }
                }
            }

            this.blankBlocks.Add(new BlankBlock(
                block.Min(b => b.X) * cell, (block.Max(b => b.X) + 1) * cell,
                block.Min(b => b.Y) * cell, (block.Max(b => b.Y) + 1) * cell));
        }
    }

    /// <summary>Mekanik onbellegine ilk giriste: engelleyen istemci dekoru; Supplies dekoruysa yer olarak da kaydedilir.</summary>
    private void NoteSupplyDoodad(IntPtr h, uint id, ulong entity, EntityReader.EntityInfo? info)
    {
        if (id < ClientEntityId) { return; }

        info ??= EntityReader.ReadInfo(h, entity, true);
        if (info is null || info.Path != DoodadPath ||
            !info.Components.TryGetValue("Animated", out var animated) ||
            !info.Components.TryGetValue("Render", out var render) ||
            DoodadModel(h, animated) is not { } model ||
            LocalPlayer.ReadPosition(h, render) is not { } p) { return; }

        this.blockingDoodads.Add((model, p.X, p.Y));
        if (!IsSupplyModel(model)) { return; }

        this.supplySites[id] = (p.X, p.Y);
        CrashLog.Write($"supply chest yeri (dekordan): ({p.X:F0}, {p.Y:F0})  {System.IO.Path.GetFileName(model)}", null);
    }

    private static bool IsSupplyModel(string model) =>
        model.Contains("/Conquerors/", StringComparison.OrdinalIgnoreCase) &&
        System.IO.Path.GetFileName(model).StartsWith("supplies", StringComparison.OrdinalIgnoreCase);

    private static string? DoodadModel(IntPtr h, ulong animated)
    {
        var target = PlayerChain.ReadPointer(h, animated + 0x288);
        var details = target < 0x10000 ? 0 : PlayerChain.ReadPointer(h, target + 0x8);
        if (details < 0x10000) { return null; }

        var head = new byte[0x30];
        return EntityReader.Read(h, details, head) ? EntityReader.ReadWString(h, head, 0x08) : null;
    }

    /// <summary>Gunluk icin " @ (x, y)": sandiklarin yeri sonradan dekorlarla karsilastirilabilsin.</summary>
    private static string PositionNote(IntPtr h, ulong render) =>
        LocalPlayer.ReadPosition(h, render) is { } p ? $" @ ({p.X:F0}, {p.Y:F0})" : "";

    /// <summary>Mekanik turunda: o an yuklu Supply Chest varligi ve acilip acilmadigi.</summary>
    private void NoteSupplyChestNow(IntPtr h, ulong render, bool opened)
    {
        if (LocalPlayer.ReadPosition(h, render) is { } p) { this.supplyChestsNow.Add((p.X, p.Y, opened)); }
    }

    /// <summary>Kesin yerler (dekordan) ve tahmini bloklar ("Supply?") cizilecek noktalara eklenir.</summary>
    private (float X, float Y, string Id, string Label)[] AddSupplySites(
        IntPtr h,
        (float X, float Y, string Id, string Label)[] spots,
        HashSet<string> seen,
        Func<string, bool> enabled)
    {
        lock (this.mechanicCache)
        {
            var chests = this.supplyChestsNow.ToArray();
            this.supplyChestsNow.Clear();
            if ((this.supplySites.Count == 0 && this.blankBlocks.Count == 0) || GameLog.Instance is not { } instance) { return spots; }

            HashSet<(int X, int Y)>? done;
            lock (SupplyDoneByInstance)
            {
                LoadSupplyDone();
                if (!SupplyDoneByInstance.TryGetValue(instance, out done))
                {
                    SupplyDoneByInstance[instance] = done = new();
                    SupplyDoneOrder.Add(instance);
                }
            }

            var extra = new List<(float X, float Y, string Id, string Label)>();
            foreach (var site in this.supplySites.Values)
            {
                var key = ((int)site.X, (int)site.Y);
                var near = chests.Where(c => Math.Abs(c.X - site.X) < SupplySiteRadius && Math.Abs(c.Y - site.Y) < SupplySiteRadius).ToArray();
                if (near.Any(c => c.Opened) && MarkSupplyDone(done, key)) { CrashLog.Write($"supply chest yeri acildi: ({site.X:F0}, {site.Y:F0})", null); }
                if (IsSupplyDone(done, key) || near.Length > 0) { continue; }

                extra.Add((site.X, site.Y, SupplyChestIcon, SupplyChestLabel));
            }

            this.AddSupplyGuesses(h, chests, done, extra);
            if (extra.Count == 0) { return spots; }

            seen.Add(SupplyChestIcon);
            return enabled(SupplyChestIcon) ? spots.Concat(extra).ToArray() : spots;
        }
    }

    /// <summary>Tahmini kamplar: Expedition'siz, toprak yiginindan baska engelleyen esyasi olan forced blank bloklari.</summary>
    private void AddSupplyGuesses(
        IntPtr h,
        (float X, float Y, bool Opened)[] chests,
        HashSet<(int X, int Y)> done,
        List<(float X, float Y, string Id, string Label)> extra)
    {
        var me = LocalPlayer.Current is { } lp ? LocalPlayer.ReadPosition(h, lp.Render) : null;
        var log = DateTime.UtcNow >= this.blankBlocksLogAt ? new List<string>() : null;
        var rows = this.blankBlocks.Select(block =>
        {
            var props = this.blockingDoodads.Where(d => block.Contains(d.X, d.Y, 100f)).Select(d => d.Model).ToList();
            return (Block: block, Props: props, Kind: BlockKind(props, this.supplySites.Values.Any(s => block.Contains(s.X, s.Y, 300f))));
        }).ToList();
        foreach (var (block, props, kind) in rows)
        {
            log?.Add($"({block.CX:F0}, {block.CY:F0}) {kind} [{string.Join(", ", props.Take(4).Select(System.IO.Path.GetFileNameWithoutExtension))}{(props.Count > 4 ? $" +{props.Count - 4}" : "")}]");
        }

        // Tahmin yalniz gerektiginde ve az ise (kullanici 18.12 MapForge: "Supply? cok fazla"; orada 16 blok vardi,
        // 13'u dekorlu blogu taklit eden siradan magara dekoruydu, sandiklarin yeri ise Supplies dekorundan belliydi):
        // - haritada Supplies dekoru varsa o bolge seti kamplarini dekoruyla isaretliyor, tahmin yok;
        // - en fazla uc aday varsa hepsi; daha fazlaysa yalniz kampta goruldugu bilinen esyalari tasiyanlar.
        var guesses = this.supplySites.Count > 0
            ? new List<BlankBlock>()
            : rows.Where(r => r.Kind == "aday").Select(r => (r.Block, Known: r.Props.Count(IsKnownCampProp))).ToList() is var all &&
              all.Count <= MaxPlainGuesses
                ? all.Select(r => r.Block).ToList()
                : all.Where(r => r.Known >= 2).Select(r => r.Block).ToList();
        foreach (var block in guesses)
        {
            var key = ((int)block.CX, (int)block.CY);
            if (IsSupplyDone(done, key)) { continue; }

            var inside = chests.Where(c => block.Contains(c.X, c.Y, SupplySiteRadius)).ToArray();
            if (inside.Any(c => c.Opened))
            {
                MarkSupplyDone(done, key);
                CrashLog.Write($"supply? blogu acildi: ({block.CX:F0}, {block.CY:F0})", null);
                continue;
            }

            if (inside.Length > 0) { block.NearSince = null; continue; }

            if (me is { } m && Math.Abs(m.X - block.CX) < SupplyGuessNear && Math.Abs(m.Y - block.CY) < SupplyGuessNear)
            {
                block.NearSince ??= DateTime.UtcNow;
                if (DateTime.UtcNow - block.NearSince.Value >= TimeSpan.FromSeconds(3))
                {
                    MarkSupplyDone(done, key);
                    CrashLog.Write($"supply? blogu bos cikti: ({block.CX:F0}, {block.CY:F0})", null);
                    continue;
                }
            }
            else
            {
                block.NearSince = null;
            }

            extra.Add((block.CX, block.CY, SupplyChestIcon, SupplyGuessLabel));
        }

        if (log is null) { return; }

        this.blankBlocksLogAt = DateTime.MaxValue;
        CrashLog.Write($"forced blank bloklari: {this.blankBlocks.Count}  {string.Join("; ", log)}", null);
    }

    private const int MaxPlainGuesses = 3;

    /// <summary>Yerin anahtari tam sayi; dosyadan ya da yuvarlanmis gunluk degerinden gelen 50 birimlik fark ayni yer.</summary>
    private static bool IsSupplyDone(HashSet<(int X, int Y)> done, (int X, int Y) key) =>
        done.Any(d => Math.Abs(d.X - key.X) <= 50 && Math.Abs(d.Y - key.Y) <= 50);

    private static bool MarkSupplyDone(HashSet<(int X, int Y)> done, (int X, int Y) key)
    {
        if (IsSupplyDone(done, key)) { return false; }

        lock (SupplyDoneByInstance)
        {
            done.Add(key);
            SaveSupplyDone();
        }

        return true;
    }

    /// <summary>SupplyDoneByInstance kilidi altinda; bir kez.</summary>
    private static void LoadSupplyDone()
    {
        if (supplyDoneLoaded) { return; }
        supplyDoneLoaded = true;
        try
        {
            if (!File.Exists(SupplyDoneFile)) { return; }
            foreach (var line in File.ReadAllLines(SupplyDoneFile))
            {
                var parts = line.Split('\t');
                if (parts.Length != 2 || SupplyDoneByInstance.ContainsKey(parts[0])) { continue; }

                var set = new HashSet<(int X, int Y)>();
                foreach (var xy in parts[1].Split(';', StringSplitOptions.RemoveEmptyEntries))
                {
                    var p = xy.Split(',');
                    if (p.Length == 2 && int.TryParse(p[0], out var x) && int.TryParse(p[1], out var y)) { set.Add((x, y)); }
                }

                SupplyDoneByInstance[parts[0]] = set;
                SupplyDoneOrder.Add(parts[0]);
            }
        }
        catch (Exception ex)
        {
            CrashLog.Write("supply-acilan.txt okunamadi", ex);
        }
    }

    /// <summary>Son SupplyDoneInstances haritanin acilan yerleri. SupplyDoneByInstance kilidi altinda.</summary>
    private static void SaveSupplyDone()
    {
        try
        {
            var lines = SupplyDoneOrder
                .Skip(Math.Max(0, SupplyDoneOrder.Count - SupplyDoneInstances))
                .Where(i => SupplyDoneByInstance.TryGetValue(i, out var set) && set.Count > 0)
                .Select(i => $"{i}\t{string.Join(";", SupplyDoneByInstance[i].Select(p => $"{p.X},{p.Y}"))}");
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(SupplyDoneFile)!);
            File.WriteAllLines(SupplyDoneFile, lines);
        }
        catch (Exception ex)
        {
            CrashLog.Write("supply-acilan.txt yazilamadi", ex);
        }
    }

    /// <summary>Sandigi olan kamplarda goruldu (UrbanPark ve Wetlands: KedgeBay kampi; Bluff: Precursor kampi).</summary>
    private static readonly string[] KnownCampProps =
    {
        "wreckedWagon07", "ScatteredCrates04", "KedgeScatter53", "KedgeScatter67", "KedgeScatter60", "KedgeScatter50",
        "villagescatter_5", "PrecursorProp04", "PrecursorProp012", "PrecursorProp058", "PrecurserRubble03",
        "PrecurserRubble_cnr04", "PrecurserRubble_cnr05", "PrecursorMachine_02",
    };

    private static bool IsKnownCampProp(string model) =>
        KnownCampProps.Contains(System.IO.Path.GetFileNameWithoutExtension(model), StringComparer.OrdinalIgnoreCase);

    private static string BlockKind(List<string> props, bool hasSite)
    {
        if (hasSite) { return "dekorlu"; }
        if (props.Any(m => m.Contains("/Leagues/Expedition/", StringComparison.OrdinalIgnoreCase))) { return "expedition"; }
        return props.Count(m => !IsFillerProp(m)) >= 2 ? "aday" : "bos";
    }

    /// <summary>
    ///     Kampla ilgisi olmayan dolgu: toprak yigini; harita bozulmasi (Maps/Corruption, rare_kill) da bos bloklara
    ///     dusuyor (MapWetlands 18.12: yalniz iki CorruptionTendril olan blok).
    /// </summary>
    private static bool IsFillerProp(string model) =>
        model.Contains("NaturalGroundScatter", StringComparison.OrdinalIgnoreCase) ||
        model.Contains("/Maps/Corruption/", StringComparison.OrdinalIgnoreCase) ||
        model.Contains("/rare_kill/", StringComparison.OrdinalIgnoreCase);

    private sealed class BlankBlock(float x0, float x1, float y0, float y1)
    {
        internal float CX => (x0 + x1) / 2f;

        internal float CY => (y0 + y1) / 2f;

        internal DateTime? NearSince { get; set; }

        internal bool Contains(float x, float y, float margin) =>
            x >= x0 - margin && x <= x1 + margin && y >= y0 - margin && y <= y1 + margin;
    }
}
