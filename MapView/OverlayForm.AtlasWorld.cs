namespace Poe2Map;

/// <summary>
///     15.12.2026 yamasindan beri oyun atlasin yalnizca bakilan cevresini yukluyor (canli: panelin 1877 ogesinden
///     402'si dolu, gerisi bos havuz); uzaktaki harita bellekte hic yok. Atlas egik bir kamerayla ciziliyor, o yuzden
///     yuklu haritalarin panel ici konumlariyla radarin sabit "dunya" duzlemi arasindaki esleme her an bir izdusum
///     (Homography). Yuklu her haritanin dunyadaki yeri bir kez hesaplanip atlas hafizasina yaziliyor (AtlasModel);
///     uzaga dusen harita bu yerden, kameranin o anki izdusumuyle ekrana tasiniyor. Yeri hic gorulmemis harita icin
///     yedek: izgara -> dunya afin uyumu (kaba; canli sinama: yon hatasi ortanca 7.5 derece; yon oku icin yeter,
///     harita bir kez yuklenince gercek yeri kullaniliyor).
/// </summary>
internal sealed partial class OverlayForm
{
    /// <summary>Dunya -> panel uyumunun ortanca hatasi bundan buyukse (panel birimi) yeni yer yazilmiyor.</summary>
    private const double WorldMaxError = 25;

    /// <summary>Her karenin izdusumu icin yeniden okunan yuklu harita sayisi.</summary>
    private const int FrameSample = 24;

    private volatile double[]? atlasGridToWorld;
    private double[]? atlasToPanel;
    private UiFinder.UiElement? atlasTemplate;
    private bool atlasWorldLogged;
    private bool atlasPointersLogged;
    private List<AtlasReader.Node> atlasKnown = new();
    private HashSet<(int, int)> atlasLoaded = new();

    /// <summary>Zamanlayici izleginde: yuklu haritalarin dunyadaki yeri; yeni olanlar hafizaya.</summary>
    private void LearnAtlasWorld(IntPtr h, List<AtlasReader.Node> built)
    {
        var placed = new List<((int, int) Cell, double X, double Y)>(built.Count);
        foreach (var n in built)
        {
            if (UiFinder.Reread(h, n.Element) is { } e)
            {
                placed.Add(((n.X, n.Y), e.RelX + (e.SizeX / 2), e.RelY + (e.SizeY / 2)));
            }
        }

        if (placed.Count < 8) { return; }

        var pairs = new List<(double X, double Y, double U, double V)>();
        foreach (var p in placed)
        {
            if (this.Atlas.TryWorld(p.Cell, out var w)) { pairs.Add((w.X, w.Y, p.X, p.Y)); }
        }

        double[] toPanel;
        var error = 0d;
        if (pairs.Count >= 8)
        {
            if (Homography.FitRobust(pairs, 8) is not { } fit) { return; }
            (toPanel, error) = fit;
            if (error > WorldMaxError) { this.LogAtlasWorld(placed.Count, pairs.Count, error, 0); return; }
        }
        else if (this.Atlas.WorldCount == 0)
        {
            toPanel = Homography.Identity; // ilk kez: dunya cercevesi bu anki panel
        }
        else
        {
            return;
        }

        if (Homography.Invert(toPanel) is not { } toWorld) { return; }

        var fresh = new List<((int, int) Cell, float X, float Y)>();
        foreach (var p in placed)
        {
            if (this.Atlas.TryWorld(p.Cell, out _)) { continue; }
            if (Homography.Apply(toWorld, p.X, p.Y) is { } w) { fresh.Add((p.Cell, (float)w.X, (float)w.Y)); }
        }

        var added = fresh.Count > 0 ? this.Atlas.AddWorld(fresh) : 0;
        if (added > 0 || this.atlasGridToWorld is null) { this.atlasGridToWorld = FitGridToWorld(this.Atlas.WorldList()); }
        this.LogAtlasWorld(placed.Count, pairs.Count, error, added);
    }

    private void LogAtlasWorld(int loaded, int known, double error, int added)
    {
        if (this.atlasWorldLogged) { return; }
        this.atlasWorldLogged = true;
        CrashLog.Write(
            $"atlas dunya: {loaded} yuklu harita, {known} yeri bilinen, uyum hatasi {error:0.0} panel birimi, " +
            $"{added} yeni yer, toplam {this.Atlas.WorldCount}", null);
    }

    private static double[]? FitGridToWorld(List<((int, int) Cell, float X, float Y)> world) =>
        world.Count < 12
            ? null
            : Homography.FitAffineRobust(world.Select(w => ((double)w.Cell.Item1, (double)w.Cell.Item2, (double)w.X, (double)w.Y)).ToList(), 50);

    /// <summary>Arayuz is parcacigi, uc karede bir: bu karenin dunya -> panel izdusumu.</summary>
    private void UpdateFrameProjection(IntPtr h, List<AtlasReader.Node> built)
    {
        var pairs = new List<(double X, double Y, double U, double V)>(FrameSample);
        var step = Math.Max(1, built.Count / (FrameSample * 2));
        UiFinder.UiElement? template = null;
        for (var i = 0; i < built.Count && pairs.Count < FrameSample; i += step)
        {
            var n = built[i];
            if (!this.Atlas.TryWorld((n.X, n.Y), out var w) || UiFinder.Reread(h, n.Element) is not { } e) { continue; }
            template ??= e;
            pairs.Add((w.X, w.Y, e.RelX + (e.SizeX / 2), e.RelY + (e.SizeY / 2)));
        }

        if (pairs.Count < 8 || Homography.FitRobust(pairs, 8) is not { } fit || fit.Error > WorldMaxError * 2)
        {
            this.atlasToPanel = null;
            return;
        }

        this.atlasToPanel = fit.H;
        this.atlasTemplate = template;
    }

    /// <summary>Yuklu olmayan haritanin ekrandaki yeri: dunyadaki yeri biliniyorsa ondan, yoksa izgaradan (kaba).</summary>
    private PointF? FarAtlasPoint(UiFinder.Projector projector, (int, int) cell)
    {
        if (this.atlasToPanel is not { } toPanel || this.atlasTemplate is not { } template) { return null; }

        (double X, double Y) world;
        if (this.Atlas.TryWorld(cell, out var known)) { world = (known.X, known.Y); }
        else if (this.atlasGridToWorld is { } grid && Homography.Apply(grid, cell.Item1, cell.Item2) is { } guess) { world = guess; }
        else { return null; }

        if (Homography.Apply(toPanel, world.X, world.Y) is not { } p) { return null; }
        var fake = template with
        {
            RelX = (float)(p.X - (template.SizeX / 2)),
            RelY = (float)(p.Y - (template.SizeY / 2)),
        };
        return projector.Center(fake) is { } c ? new PointF(c.X, c.Y) : null;
    }

    private static bool NearScreen(Size size, PointF p) =>
        Math.Abs(p.X) <= FarScreens * size.Width && Math.Abs(p.Y) <= FarScreens * size.Height;

    /// <summary>
    ///     Yuklu olmayan (uzaktaki) bilinen haritalar: hedefin yeri, aramanin ve uyari kutusunun eslesmeleri.
    ///     Ekran disindakiler oka, ekrandakiler halkaya gider.
    /// </summary>
    private void AddFarAtlasNodes(
        Graphics g, Size size, UiFinder.Projector projector, string query, string[] alerts, (int, int)[] targets,
        Dictionary<(int, int), PointF> places, List<(AtlasReader.Node Node, PointF At)> sought, float radius,
        ref int found)
    {
        if (this.atlasToPanel is null) { return; }

        foreach (var target in targets)
        {
            if (places.ContainsKey(target) || this.atlasLoaded.Contains(target)) { continue; }
            if (this.FarAtlasPoint(projector, target) is { } p && NearScreen(size, p)) { places[target] = p; }
        }

        if (query.Length == 0 && alerts.Length == 0) { return; }
        foreach (var node in this.atlasKnown)
        {
            var cell = (node.X, node.Y);
            if (node.Completed || node.Failed || this.atlasLoaded.Contains(cell)) { continue; }

            var match = query.Length > 0 && AtlasModel.Matches(node, query);
            var alert = alerts.Length > 0 && AlertMatch(node.Name, alerts);
            if (!match && !alert) { continue; }
            if (match) { found++; }
            if (this.FarAtlasPoint(projector, cell) is not { } p || !NearScreen(size, p)) { continue; }

            places[cell] = p;
            if (p.X < 0 || p.Y < 0 || p.X > size.Width || p.Y > size.Height) { sought.Add((node, p)); continue; }

            var color = this.BiomeColor(node.Biome);
            g.DrawEllipse(AtlasPen(color, match ? 3f : 2f), p.X - radius, p.Y - radius, radius * 2, radius * 2);
            if (alert) { MarkAtlasNode(g, p, radius, AlertPointerColor); }
            DrawAtlasText(g, node.Name, color, p.X, p.Y - radius - 17);
        }
    }
}
