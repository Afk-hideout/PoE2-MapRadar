namespace Poe2Map;

/// <summary>
///     Atlasta birden fazla hedef: her hedefe ayri renkte en kisa rota, adim numaralari, ustte hedef
///     basina bir satir. Bitirilen ya da basarisiz olunan hedef kendiliginden dusuyor. Hedefler her
///     degisiklikte dosyaya yaziliyor (atlas-hedefler.txt), program yeniden acilinca geri geliyor.
///     Rotalarin hepsi ayni agactan (AtlasModel.Tree) ciktigi icin ortak bir haritanin
///     numarasi her rotada ayni; o yuzden numara bir kez yaziliyor.
/// </summary>
internal sealed partial class OverlayForm
{
    private static readonly Color[] RouteColors =
    {
        Color.FromArgb(0, 235, 235),
        Color.FromArgb(255, 110, 255),
        Color.FromArgb(255, 170, 40),
        Color.FromArgb(140, 255, 90),
        Color.FromArgb(120, 160, 255),
        Color.FromArgb(255, 90, 90),
    };

    private static readonly object TargetFileGate = new();

    // Ayar penceresi (UI izlegi) ve atlas okuyucu (zamanlayici izlegi) degistiriyor: her degisiklik yeni dizi.
    private (int, int)[] atlasTargets = Array.Empty<(int, int)>();
    private int targetsLoaded;

    private static string TargetPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "poe2-map", "atlas-hedefler.txt");

    internal IReadOnlyList<(int, int)> AtlasTargets => this.TargetArray();

    /// <summary>Hedefler; ilk cagrida dosyadan yuklenir (dosyaya yazmadan once yuklenmis olmali).</summary>
    private (int, int)[] TargetArray()
    {
        if (Volatile.Read(ref this.targetsLoaded) == 0)
        {
            lock (TargetFileGate)
            {
                if (this.targetsLoaded == 0)
                {
                    try
                    {
                        if (File.Exists(TargetPath))
                        {
                            var cells = new List<(int, int)>();
                            foreach (var line in File.ReadAllLines(TargetPath))
                            {
                                var p = line.Split(',');
                                if (p.Length == 2 && int.TryParse(p[0], out var x) && int.TryParse(p[1], out var y) && !cells.Contains((x, y)))
                                {
                                    cells.Add((x, y));
                                }
                            }

                            Volatile.Write(ref this.atlasTargets, cells.ToArray());
                        }
                    }
                    catch (Exception ex)
                    {
                        CrashLog.Write("atlas hedefleri okunamadi", ex);
                    }

                    Volatile.Write(ref this.targetsLoaded, 1);
                }
            }
        }

        return Volatile.Read(ref this.atlasTargets);
    }

    /// <summary>Son hali yaziyor (iki izlek ust uste degistirse de dosyada en yenisi kalsin).</summary>
    private void SaveTargets()
    {
        lock (TargetFileGate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(TargetPath)!);
                File.WriteAllLines(TargetPath, Volatile.Read(ref this.atlasTargets).Select(c => $"{c.Item1},{c.Item2}"));
            }
            catch (Exception ex)
            {
                CrashLog.Write("atlas hedefleri yazilamadi", ex);
            }
        }
    }

    internal void AddAtlasTarget((int, int) cell) =>
        this.ChangeTargets(t => t.Contains(cell) ? t : t.Append(cell).ToArray(), true, "eklendi");

    internal void RemoveAtlasTarget((int, int) cell) =>
        this.ChangeTargets(t => t.Contains(cell) ? t.Where(c => c != cell).ToArray() : t, true, "cikarildi");

    internal void ClearAtlasTargets() =>
        this.ChangeTargets(t => t.Length == 0 ? t : Array.Empty<(int, int)>(), true, "hepsi silindi");

    /// <summary>Atlas her okundugunda: bitirilen ya da basarisiz olunan hedefleri dusurur.</summary>
    private void DropFinishedTargets() =>
        this.ChangeTargets(t => t.Any(this.Atlas.IsDone) ? t.Where(c => !this.Atlas.IsDone(c)).ToArray() : t, false, "bitti, dustu");

    private void ChangeTargets(Func<(int, int)[], (int, int)[]> change, bool invalidate, string why)
    {
        this.TargetArray();
        while (true)
        {
            var before = Volatile.Read(ref this.atlasTargets);
            var after = change(before);
            if (ReferenceEquals(before, after)) { return; }
            if (ReferenceEquals(Interlocked.CompareExchange(ref this.atlasTargets, after, before), before)) { break; }
        }

        this.SaveTargets();
        var now = Volatile.Read(ref this.atlasTargets);
        CrashLog.Write($"atlas hedefleri {why}: {(now.Length == 0 ? "-" : string.Join("; ", now.Select(c => $"{this.Atlas.NameOf(c) ?? "?"} [{c.Item1},{c.Item2}]")))}", null);
        if (invalidate) { this.Invalidate(); }
    }

    private static Color RouteColor(int index) => RouteColors[index % RouteColors.Length];

    private void PaintAtlasRoutes(
        Graphics g, Size size, (int, int)[] targets, List<List<(int, int)>> routes,
        Dictionary<(int, int), PointF> places, float radius, List<AtlasPointer> pointers, List<RectangleF> taken)
    {
        using var shadow = new Pen(Color.FromArgb(20, 20, 20), 8f);
        for (var t = 0; t < targets.Length; t++)
        {
            using var line = new Pen(RouteColor(t), 4f);
            var route = routes[t];
            for (var i = 1; i < route.Count; i++)
            {
                if (!places.TryGetValue(route[i - 1], out var a) || !places.TryGetValue(route[i], out var b)) { continue; }
                g.DrawLine(shadow, a, b);
                g.DrawLine(line, a, b);
            }
        }

        var numbered = new HashSet<(int, int)>();
        foreach (var route in routes)
        {
            for (var i = 0; i < route.Count - 1; i++)
            {
                if (numbered.Add(route[i]) && places.TryGetValue(route[i], out var p))
                {
                    DrawAtlasText(g, (i + 1).ToString(), Color.White, p.X, p.Y + radius + 2);
                }
            }
        }

        // Cok hedefte bilgi satirlari tek sutunda ekranin ortasina kadar inmesin: dort sutun, kisa yazi.
        var brief = targets.Length > BriefTargets;
        for (var t = 0; t < targets.Length; t++)
        {
            var infoX = brief ? size.Width * ((t % 4) + 0.5f) / 4f : size.Width / 2f;
            var infoTop = brief ? 60f + (t / 4 * 18f) : 60f + (t * 20f);
            this.PaintAtlasGoal(g, size, targets[t], routes[t], places, radius, RouteColor(t), infoX, infoTop, brief, pointers, taken);
        }
    }

    private const int BriefTargets = 8;

    private void PaintAtlasGoal(
        Graphics g, Size size, (int, int) goal, List<(int, int)> route,
        Dictionary<(int, int), PointF> places, float radius, Color color, float infoX, float infoTop, bool brief,
        List<AtlasPointer> pointers, List<RectangleF> taken)
    {
        var name = this.Atlas.NameOf(goal) ?? "target";
        string info;
        if (brief)
        {
            info = route.Count == 0 ? $"{name}: no route" : $"{name}: {route.Count - 1} before";
        }
        else
        {
            info = route.Count == 0
                ? $"{name}: no known route (pan the atlas towards it)"
                : $"{name}: {route.Count - 1} maps before it, {route.Count} including it";
            var hidden = route.Count(cell => !places.ContainsKey(cell));
            if (hidden > 0) { info += $"  ({hidden} not on screen yet)"; }
        }

        taken.Add(DrawAtlasText(g, info, color, infoX, infoTop));

        if (!places.TryGetValue(goal, out var at)) { return; }

        var inside = at.X >= 0 && at.Y >= 0 && at.X <= size.Width && at.Y <= size.Height;
        if (inside)
        {
            using var mark = new Pen(color, 4f);
            var r = radius * 1.6f;
            g.DrawEllipse(mark, at.X - r, at.Y - r, r * 2, r * 2);
            return;
        }

        // ekran disindaki hedef: kenarda yonunu gosteren ok (OverlayForm.AtlasPointers.cs)
        pointers.Add(new AtlasPointer(at, name, color, PointerDistance(size, at)));
    }
}
