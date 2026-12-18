namespace Poe2Map;

/// <summary>
///     Conquerors Supplies (18.12.2026, kullanici istegi):
///     1. Atlasta "Abundant with War Supplies" haritalari: dugum icerik simgesi IncreasedSupplies (MapScan/AtlasContent.cs).
///        Yuklu dugumler 10 sn'de bir yeniden bakiliyor; isaretli olanlar acik kahverengi halka ve "War Supplies".
///     2. Supplies sayaci: oyunun gizli kalan kaynak cubugundaki yazi (gold, supplies, ucuncu deger). Yapisi:
///        R.3.0.0.{0,1,2}.1 sayilar ve R.2.1 == R.3.0.0.2.1; sablon kopyasi (123.456) eleniyor. Her alan
///        degisiminde okunuyor; artis bir haritadan cikarken olduysa o haritaya yaziliyor (supplies-gecmis.txt).
/// </summary>
internal sealed partial class OverlayForm
{
    private static readonly Color SupplyColor = Color.FromArgb(210, 180, 140);
    private static readonly TimeSpan SupplyRecheck = TimeSpan.FromSeconds(10);

    private readonly Dictionary<(int X, int Y), DateTime> supplyChecked = new();
    private volatile HashSet<(int X, int Y)> supplyCells = new();
    private string supplyCellsLogged = "";

    private ulong suppliesText;
    private int? suppliesValue;
    private int suppliesGeneration = -1;
    private string? suppliesArea;
    private string? suppliesInstance;
    private DateTime nextSuppliesSearch = DateTime.MinValue;
    private List<(DateTime When, string Area, string Instance, int Gain)>? suppliesHistory;
    private volatile string suppliesLine = "";
    private volatile string suppliesBestLine = "";

    private static string SuppliesHistoryPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "poe2-map", "supplies-gecmis.txt");

    /// <summary>Arka plan (RefreshAtlas): okunan dugumlerin icerigi; War Supplies olanlar supplyCells'e.</summary>
    private void RefreshSupplyNodes(IntPtr h, List<AtlasReader.Node> built)
    {
        var now = DateTime.UtcNow;
        var cells = new HashSet<(int X, int Y)>(this.supplyCells);
        foreach (var n in built)
        {
            var cell = (n.X, n.Y);
            if (this.supplyChecked.TryGetValue(cell, out var at) && now - at < SupplyRecheck) { continue; }
            this.supplyChecked[cell] = now;
            if (!n.Completed && AtlasContent.Ids(h, n.Element).Contains(AtlasContent.WarSupplies)) { cells.Add(cell); }
            else { cells.Remove(cell); }
        }

        this.supplyCells = cells;
        var names = string.Join(", ", built.Where(n => cells.Contains((n.X, n.Y))).Select(n => $"{n.Name} ({n.X},{n.Y})").OrderBy(s => s));
        if (names != this.supplyCellsLogged)
        {
            this.supplyCellsLogged = names;
            CrashLog.Write($"atlas war supplies: {cells.Count} dugum: {names}", null);
        }
    }

    /// <summary>War Supplies isareti: dis halka ve dugumun altinda yazi.</summary>
    private static void PaintSupplyMark(Graphics g, PointF p, float radius)
    {
        var r = radius + 6;
        g.DrawEllipse(AtlasPen(SupplyColor, 2f), p.X - r, p.Y - r, r * 2, r * 2);
        DrawAtlasText(g, "War Supplies", SupplyColor, p.X, p.Y + radius + 4);
    }

    /// <summary>Atlasin ustune Supplies satiri (ve lig gorunumunde en iyi haritalar).</summary>
    private void PaintSuppliesHeader(Graphics g, Size size, float top, List<RectangleF> taken)
    {
        var line = this.suppliesLine;
        if (line.Length == 0) { return; }
        taken.Add(DrawAtlasText(g, line, SupplyColor, size.Width / 2f, top));
        var best = this.suppliesBestLine;
        if (this.atlasLeagueOnly && best.Length > 0) { taken.Add(DrawAtlasText(g, best, SupplyColor, size.Width / 2f, top + 20)); }
    }

    /// <summary>Arka plan (RefreshAtlas, 700 ms): alan degistiyse Supplies'i oku, haritanin kazancini yaz.</summary>
    private void TrackSupplies(IntPtr h, ulong anyElement)
    {
        var generation = GameLog.Generation;
        if (generation == this.suppliesGeneration) { return; }
        if (this.ReadSupplies(h, anyElement) is not { } value) { return; }

        this.suppliesGeneration = generation;
        this.suppliesHistory ??= LoadSuppliesHistory();
        var before = this.suppliesValue;
        var leftArea = this.suppliesArea;
        var leftInstance = this.suppliesInstance;
        this.suppliesValue = value;
        this.suppliesArea = GameLog.AreaId;
        this.suppliesInstance = GameLog.Instance;

        if (before is { } old && value > old && leftArea is { } area && IsSupplyMap(area))
        {
            var gain = value - old;
            this.suppliesHistory.Add((DateTime.Now, area, leftInstance ?? area, gain));
            try
            {
                File.AppendAllLines(SuppliesHistoryPath, new[] { $"{DateTime.Now:yyyy-MM-dd HH:mm}\t{area}\t{leftInstance ?? area}\t{gain}" });
            }
            catch (Exception ex) { CrashLog.Write("supplies gecmisi yazilamadi", ex); }
            CrashLog.Write($"supplies: {value} (+{gain} {area})", null);
        }
        else if (before != value)
        {
            CrashLog.Write($"supplies: {value}{(before is { } b ? $" ({value - b:+0;-0})" : "")}", null);
        }

        this.UpdateSuppliesLines();
    }

    private void UpdateSuppliesLines()
    {
        var history = this.suppliesHistory ?? new();
        var value = this.suppliesValue;
        if (value is null) { this.suppliesLine = ""; return; }
        var last = history.Count > 0 ? history[^1] : default;
        var lastText = last.Area is null ? "" : $"   last map: {this.MapName(last.Area)} +{last.Gain:N0}";
        this.suppliesLine = $"Supplies {value:N0}{lastText}";

        // haritanin bir girisindeki toplam (ayni ornege portalla donulduyse birlesir), sonra haritanin ortalamasi
        var best = history
            .GroupBy(x => (x.Area, x.Instance))
            .Select(g => (g.Key.Area, Gain: g.Sum(x => x.Gain)))
            .GroupBy(x => x.Area)
            .Select(g => (Area: g.Key, Average: g.Average(x => x.Gain), Runs: g.Count()))
            .OrderByDescending(x => x.Average)
            .Take(3)
            .Select(x => $"{this.MapName(x.Area)} {x.Average:N0} ({x.Runs} run{(x.Runs == 1 ? "" : "s")})");
        var bestText = string.Join("   ", best);
        this.suppliesBestLine = bestText.Length > 0 ? $"Best maps for Supplies (average): {bestText}" : "";
    }

    private static bool IsSupplyMap(string area) =>
        area.StartsWith("Map", StringComparison.Ordinal) || area.Contains("_Endgame", StringComparison.Ordinal);

    private string MapName(string area)
    {
        var known = this.Atlas.All().FirstOrDefault(n => n.Id == area);
        if (known.Name is { Length: > 0 } name) { return name; }
        var bare = area.StartsWith("Map", StringComparison.Ordinal) ? area[3..] : area;
        return System.Text.RegularExpressions.Regex.Replace(bare, "(?<=[a-z])(?=[A-Z])", " ");
    }

    private static List<(DateTime When, string Area, string Instance, int Gain)> LoadSuppliesHistory()
    {
        var list = new List<(DateTime, string, string, int)>();
        try
        {
            if (!File.Exists(SuppliesHistoryPath)) { return list; }
            foreach (var line in File.ReadAllLines(SuppliesHistoryPath))
            {
                var p = line.Split('\t');
                if (p.Length >= 4 && DateTime.TryParse(p[0], out var when) && int.TryParse(p[3], out var gain)) { list.Add((when, p[1], p[2], gain)); }
            }
        }
        catch (Exception ex) { CrashLog.Write("supplies gecmisi okunamadi", ex); }
        return list;
    }

    /// <summary>Supplies sayisi: bilinen yazi ogesinden; yoksa (en sik 20 sn'de bir) UI agacinda aranir.</summary>
    private int? ReadSupplies(IntPtr h, ulong anyElement)
    {
        if (this.suppliesText != 0 && Number(UiText.TextAt(h, this.suppliesText)) is { } known) { return known; }
        if (DateTime.UtcNow < this.nextSuppliesSearch) { return null; }
        this.nextSuppliesSearch = DateTime.UtcNow.AddSeconds(20);
        this.suppliesText = FindSuppliesText(h, UiText.Root(h, anyElement));
        CrashLog.Write(this.suppliesText != 0 ? $"supplies yazisi bulundu 0x{this.suppliesText:X}" : "supplies yazisi bulunamadi", null);
        return this.suppliesText != 0 ? Number(UiText.TextAt(h, this.suppliesText)) : null;
    }

    private static ulong FindSuppliesText(IntPtr h, ulong root)
    {
        if (root == 0) { return 0; }
        var queue = new Queue<(ulong A, int D)>();
        queue.Enqueue((root, 0));
        var seen = new HashSet<ulong> { root };
        while (queue.Count > 0 && seen.Count < 90000)
        {
            var (a, d) = queue.Dequeue();
            var kids = AtlasReader.Children(h, a);
            if (kids.Count >= 4 && SupplyBar(h, kids) is { } found) { return found; }
            if (d >= 24) { continue; }
            foreach (var c in kids) { if (seen.Add(c)) { queue.Enqueue((c, d + 1)); } }
        }

        return 0;
    }

    /// <summary>R'nin cocuklari: R.2.1 sayi, R.3.0.0.{0,1,2}.1 sayilar, R.2.1 == R.3.0.0.2.1, gold != supplies.</summary>
    private static ulong? SupplyBar(IntPtr h, IReadOnlyList<ulong> r)
    {
        var x = Number(UiText.TextAt(h, Child(h, r[2], 1)));
        if (x is null) { return null; }
        var bar = Child(h, Child(h, r[3], 0), 0);
        var cells = bar == 0 ? Array.Empty<ulong>() : AtlasReader.Children(h, bar);
        if (cells.Count < 3) { return null; }
        var texts = cells.Take(3).Select(c => Child(h, c, 1)).ToArray();
        var values = texts.Select(t => Number(UiText.TextAt(h, t))).ToArray();
        if (values.Any(v => v is null) || values[2] != x || values[0] == values[1]) { return null; }
        return texts[1];
    }

    private static ulong Child(IntPtr h, ulong element, int index)
    {
        if (element == 0) { return 0; }
        var kids = AtlasReader.Children(h, element);
        return index < kids.Count ? kids[index] : 0;
    }

    private static int? Number(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) { return null; }
        var digits = text.Trim().Replace(".", "", StringComparison.Ordinal).Replace(",", "", StringComparison.Ordinal);
        return digits.Length is > 0 and <= 10 && digits.All(char.IsDigit) && int.TryParse(digits, out var v) ? v : null;
    }
}
