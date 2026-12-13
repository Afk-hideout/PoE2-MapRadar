using System.Drawing.Drawing2D;

namespace Poe2Map;

/// <summary>
///     Atlas ekrani acikken: her haritanin cevresine biome renginde halka, aramada yalnizca
///     eslesenler, secilen hedefe en kisa rota. Zemin haritasi o sirada cizilmiyor.
/// </summary>
internal sealed partial class OverlayForm
{
    internal static readonly Color[] DefaultBiomeColors =
    {
        Color.FromArgb(61, 165, 255),   // Water
        Color.FromArgb(200, 200, 200),  // Mountain
        Color.FromArgb(124, 252, 0),    // Grass
        Color.FromArgb(30, 158, 58),    // Forest
        Color.FromArgb(160, 130, 40),   // Swamp
        Color.FromArgb(255, 210, 60),   // Desert
        Color.FromArgb(255, 80, 80),    // Ezomyte City
        Color.FromArgb(255, 150, 40),   // Faridun City
        Color.FromArgb(230, 70, 230),   // Vaal City
        Color.FromArgb(155, 105, 255),  // Breach City
        Color.FromArgb(45, 95, 215),    // Ocean
        Color.FromArgb(0, 230, 200),    // Island
        Color.FromArgb(255, 255, 255),  // Oriath City
    };

    private static readonly Font AtlasFont = new("Segoe UI", 9f, FontStyle.Bold);

    internal readonly AtlasModel Atlas = new();
    private Color[] biomeColors = DefaultBiomeColors;
    private bool atlasColoring = true;
    private int atlasRing = 10;
    private string atlasQuery = "";
    private (int, int)? atlasTarget;

    private System.Threading.Timer? atlasTimer;
    private ulong atlasPanel;
    private int atlasRefreshing;
    private DateTime nextPanelSearch = DateTime.MinValue;
    private volatile List<AtlasReader.Node> atlasBuilt = new();
    private volatile Dictionary<(int, int), (int, int)> atlasTree = new();
    private readonly Dictionary<ulong, (string Id, string Name)?> atlasNames = new();

    internal void SetAtlasStyle(bool coloring, int ring, Color[] colors)
    {
        this.atlasColoring = coloring;
        this.atlasRing = ring;
        this.biomeColors = (Color[])colors.Clone();
        this.Invalidate();
    }

    internal void SetAtlasSearch(string query) { this.atlasQuery = query.Trim(); this.Invalidate(); }

    internal void SetAtlasTarget((int, int)? target) { this.atlasTarget = target; this.Invalidate(); }

    internal (int, int)? AtlasTarget => this.atlasTarget;

    internal string AtlasQuery => this.atlasQuery;

    internal Dictionary<(int, int), (int, int)> AtlasTree => this.atlasTree;

    private static string AtlasMemoryPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "poe2-map", "atlas-hafiza.txt");

    private void StartAtlasTracking()
    {
        try { this.Atlas.Load(AtlasMemoryPath); this.atlasTree = this.Atlas.Tree(); }
        catch (Exception ex) { CrashLog.Write("atlas hafizasi okunamadi", ex); }

        this.atlasTimer = new System.Threading.Timer(_ => this.RefreshAtlas(), null, 1000, 700);
        this.Disposed += (_, _) => this.atlasTimer?.Dispose();
    }

    /// <summary>Arka planda: paneli bul, dugum ve baglantilari oku, modele ekle.</summary>
    private void RefreshAtlas()
    {
        if (Interlocked.Exchange(ref this.atlasRefreshing, 1) == 1) { return; }

        try
        {
            var h = this.handle;
            var element = this.MapElement;
            if (h == IntPtr.Zero || element == 0) { return; }

            var shown = this.atlasPanel != 0 && AtlasReader.EdgeCount(h, this.atlasPanel) > 0 &&
                        UiFinder.ChildProjector(h, this.atlasPanel, 1920, 1080) is { Visible: true };
            if (!shown)
            {
                // Atlas oyunda bir kez acilana kadar panel bos. Oyun atlasi bazen yeni bir panelde aciyor;
                // eskisi baglanti vektorunu koruyup gizli kaliyor (2026-12-13: 0x...5CE10 gizli, 895 kenar,
                // 0 cocuk), o yuzden panel gorunmuyorsa da yeniden araniyor. Arama ~30 ms, uc saniyede bir yeter.
                if (DateTime.UtcNow < this.nextPanelSearch) { return; }
                this.nextPanelSearch = DateTime.UtcNow.AddSeconds(3);
                var found = AtlasReader.FindPanel(h, element);
                if (found != this.atlasPanel)
                {
                    this.atlasPanel = found;
                    this.atlasNames.Clear();
                    if (found != 0) { CrashLog.Write($"atlas paneli bulundu 0x{found:X}", null); }
                }

                if (found == 0) { this.atlasBuilt = new(); return; }
                if (UiFinder.ChildProjector(h, found, 1920, 1080) is not { Visible: true }) { return; }
            }

            var built = AtlasReader.ReadNodes(h, this.atlasPanel, this.atlasNames);
            this.Atlas.Merge(built, AtlasReader.ReadEdges(h, this.atlasPanel));
            this.atlasBuilt = built;
            this.atlasTree = this.Atlas.Tree();
            this.Atlas.Save(AtlasMemoryPath);
        }
        catch (Exception ex)
        {
            CrashLog.Write("atlas okuma", ex);
        }
        finally
        {
            Interlocked.Exchange(ref this.atlasRefreshing, 0);
        }
    }

    /// <summary>Atlas aciksa cizer ve true doner.</summary>
    private bool PaintAtlas(PaintEventArgs e)
    {
        if (this.atlasTimer is null) { this.StartAtlasTracking(); }

        var h = this.handle;
        var panel = this.atlasPanel;
        var built = this.atlasBuilt;
        if (h == IntPtr.Zero || panel == 0 || built.Count == 0) { return false; }

        var size = this.ClientSize;
        if (UiFinder.ChildProjector(h, panel, size.Width, size.Height) is not { Visible: true } projector) { return false; }

        var g = e.Graphics;
        g.Clear(Color.Black); // arka plan artik ayrica boyanmiyor (OnPaintBackground bos)
        g.SmoothingMode = SmoothingMode.None; // saydamlik anahtariyla kenar yumusatma siyah hale birakiyor
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.SingleBitPerPixelGridFit;

        var query = this.atlasQuery;
        var target = this.atlasTarget;
        var route = target is { } t ? AtlasModel.Route(this.atlasTree, t) : new List<(int, int)>();
        var onRoute = route.ToHashSet();
        var places = new Dictionary<(int, int), PointF>();
        var radius = this.atlasRing * size.Height / 1080f;

        foreach (var node in built)
        {
            // bitirilen ve basarisiz olunan haritalar hic isaretlenmiyor (halka da ad da yok)
            if (node.Completed || node.Failed) { continue; }

            var cell = (node.X, node.Y);
            var match = AtlasModel.Matches(node, query);
            var special = onRoute.Contains(cell) || cell == target;
            var wanted = query.Length > 0 ? match : this.atlasColoring;
            if (!wanted && !special) { continue; }

            if (projector.Center(h, node.Element) is not { } c) { continue; }
            // gorus alaninin cok disindaki (arkada kalan) konumlar anlamsiz
            if (c.X < -size.Width || c.X > 2 * size.Width || c.Y < -size.Height || c.Y > 2 * size.Height) { continue; }

            var point = new PointF(c.X, c.Y);
            places[cell] = point;
            if (!wanted || c.X < 0 || c.Y < 0 || c.X > size.Width || c.Y > size.Height) { continue; }

            var color = this.BiomeColor(node.Biome);
            using var pen = new Pen(color, match ? 3f : 2f);
            g.DrawEllipse(pen, point.X - radius, point.Y - radius, radius * 2, radius * 2);
            DrawAtlasText(g, node.Name, color, point.X, point.Y - radius - 17);
        }

        if (query.Length > 0) { DrawAtlasText(g, $"Search: {query}", Color.White, size.Width / 2f, 38); }
        if (target is { } goal) { this.PaintAtlasRoute(g, size, route, places, goal, radius); }
        return true;
    }

    private void PaintAtlasRoute(
        Graphics g, Size size, List<(int, int)> route, Dictionary<(int, int), PointF> places,
        (int, int) goal, float radius)
    {
        using var shadow = new Pen(Color.FromArgb(20, 20, 20), 8f);
        using var line = new Pen(Color.FromArgb(0, 235, 235), 4f);
        for (var i = 1; i < route.Count; i++)
        {
            if (!places.TryGetValue(route[i - 1], out var a) || !places.TryGetValue(route[i], out var b)) { continue; }
            g.DrawLine(shadow, a, b);
            g.DrawLine(line, a, b);
        }

        for (var i = 0; i < route.Count - 1; i++)
        {
            if (places.TryGetValue(route[i], out var p)) { DrawAtlasText(g, (i + 1).ToString(), Color.White, p.X, p.Y + radius + 2); }
        }

        var name = this.Atlas.NameOf(goal) ?? "target";
        var info = route.Count == 0
            ? $"{name}: no known route (pan the atlas towards it)"
            : $"{name}: {route.Count - 1} maps before it, {route.Count} including it";
        var hidden = route.Count(cell => !places.ContainsKey(cell));
        if (hidden > 0) { info += $"  ({hidden} not on screen yet)"; }
        DrawAtlasText(g, info, Color.FromArgb(255, 240, 120), size.Width / 2f, 60);

        if (!places.TryGetValue(goal, out var at)) { return; }

        var inside = at.X >= 0 && at.Y >= 0 && at.X <= size.Width && at.Y <= size.Height;
        if (inside)
        {
            using var mark = new Pen(Color.FromArgb(255, 240, 120), 4f);
            var r = radius * 1.6f;
            g.DrawEllipse(mark, at.X - r, at.Y - r, r * 2, r * 2);
            return;
        }

        // ekran disindaki hedef: kenarda yonunu gosteren ok
        var center = new PointF(size.Width / 2f, size.Height / 2f);
        var dx = at.X - center.X;
        var dy = at.Y - center.Y;
        var scale = Math.Min((center.X - 80) / Math.Max(1f, Math.Abs(dx)), (center.Y - 80) / Math.Max(1f, Math.Abs(dy)));
        var tip = new PointF(center.X + (dx * scale), center.Y + (dy * scale));
        using var arrow = new Pen(Color.FromArgb(255, 240, 120), 6f) { CustomEndCap = new AdjustableArrowCap(4, 4) };
        var length = Math.Max(1f, MathF.Sqrt((dx * dx) + (dy * dy)));
        g.DrawLine(arrow, tip.X - (dx / length * 50), tip.Y - (dy / length * 50), tip.X, tip.Y);
        DrawAtlasText(g, name, Color.FromArgb(255, 240, 120), tip.X, tip.Y + 8);
    }

    private Color BiomeColor(int biome) =>
        biome >= 0 && biome < this.biomeColors.Length ? this.biomeColors[biome] : Color.Gray;

    private static void DrawAtlasText(Graphics g, string text, Color color, float centerX, float top)
    {
        var size = g.MeasureString(text, AtlasFont);
        var x = centerX - (size.Width / 2f);
        using var back = new SolidBrush(Color.FromArgb(20, 20, 20));
        using var front = new SolidBrush(color);
        g.FillRectangle(back, x, top, size.Width, size.Height);
        g.DrawString(text, AtlasFont, front, x, top);
    }
}
