using System.Drawing.Drawing2D;

namespace Poe2Map;

/// <summary>
///     Atlas ekrani acikken: her haritanin cevresine biome renginde halka, aramada yalnizca
///     eslesenler, secilen hedeflere en kisa rota (OverlayForm.AtlasTargets.cs), ekran disinda kalan aranan
///     haritalara kenarda ok (OverlayForm.AtlasPointers.cs). Oyunun yuklemedigi uzak haritalarin yeri
///     OverlayForm.AtlasWorld.cs'te hesaplaniyor. Zemin haritasi o sirada cizilmiyor.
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

    /// <summary>Atlas acikken radarin kisayoluyla (FlipKey) gizlendi mi; atlas kapanip acilinca da gizli kalir.</summary>
    private bool atlasHidden;

    private System.Threading.Timer? atlasTimer;
    private ulong atlasPanel;
    private int atlasRefreshing;
    private DateTime nextPanelSearch = DateTime.MinValue;

    // Dugum listesi buyuk (18.12.2026: 13.206 cocuk, her okuma ~26.000 bellek okumasi): cocuk vektoru degismediyse
    // bes saniye ayni liste kullaniliyor; atlas her acilista ve panel degisince hemen yeniden okunuyor.
    private (ulong First, int Bytes) atlasStamp;
    private DateTime nextNodeRead = DateTime.MinValue;
    private bool atlasWasOpen;
    private volatile List<AtlasReader.Node> atlasBuilt = new();
    private readonly Dictionary<ulong, UiFinder.UiElement> atlasNodes = new();
    private List<AtlasReader.Node>? atlasNodesFor;
    private int atlasFrame;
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

            // Oyunun gunlugu atlas kapali diyorsa bellekte hic arama/okuma yok. Gunluk bulunamazsa (null)
            // eskisi gibi uc saniyede bir panel araniyor. Atlas acildigi anda arama beklemeden yapiliyor.
            GameLog.Poll(h);
            this.TrackSupplies(h, element);
            this.DropEnteredTargets();
            var open = GameLog.AtlasOpen;
            if (open != false) { this.RefreshAtlasOnly(); }
            if (open == false)
            {
                if (this.atlasWasOpen) { this.atlasWasOpen = false; CrashLog.Write("atlas kapandi (oyun gunlugu)", null); }
                this.atlasMisses = 0;
                return;
            }

            if (open == true && !this.atlasWasOpen)
            {
                this.atlasWasOpen = true;
                this.atlasModelLogged = false;
                this.atlasPointersLogged = false;
                this.nextPanelSearch = DateTime.MinValue;
                this.nextNodeRead = DateTime.MinValue;
                CrashLog.Write("atlas acildi (oyun gunlugu)", null);
            }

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
                    if (found != 0)
                    {
                        CrashLog.Write($"atlas paneli bulundu 0x{found:X} (baglantilar +0x{AtlasReader.EdgesOffset:X})", null);
                    }
                }

                if (found == 0)
                {
                    this.atlasBuilt = new();
                    if (open == true) { this.NoteAtlasMiss(); }
                    return;
                }
                if (UiFinder.ChildProjector(h, found, 1920, 1080) is not { Visible: true }) { return; }
            }

            var stamp = AtlasReader.ChildrenStamp(h, this.atlasPanel);
            if (stamp == this.atlasStamp && DateTime.UtcNow < this.nextNodeRead && this.atlasBuilt.Count > 0) { return; }
            this.atlasStamp = stamp;
            this.nextNodeRead = DateTime.UtcNow.AddSeconds(5);

            var built = AtlasReader.ReadNodes(h, this.atlasPanel, this.atlasNames);
            // Olu arayuzde kalan eski panel baglantilarini koruyup dugumsuz kaliyor: yeniden aransin.
            if (built.Count == 0) { this.atlasPanel = 0; this.atlasBuilt = built; return; }
            this.atlasMisses = 0;
            this.Atlas.Merge(built, AtlasReader.ReadEdges(h, this.atlasPanel));
            this.atlasBuilt = built;
            this.RefreshSupplyNodes(h, built);
            this.RefreshHideoutRewards(h, built); // uyarilardan once: uyari kutusu odulu de yazsin

            this.atlasTree = this.Atlas.Tree();
            this.DropFinishedTargets();
            this.CheckAtlasAlerts(built, this.atlasTree);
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
        if (GameLog.AtlasOpen == false) { return false; }
        if (this.atlasHidden && GameLog.AtlasOpen == true)
        {
            e.Graphics.Clear(Color.Black); // gizli: ne atlas ne radar
            return true;
        }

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

        // lig gorunumu (F7, OverlayForm.AtlasLeague.cs): yalnizca lig dugumleri; arama, uyari ve rotalar yok
        var leagueOnly = this.atlasLeagueOnly;
        var query = leagueOnly ? "" : this.atlasQuery;
        // arama varken aramaya uyanlar aranan; arama yokken uyari kutusundaki adlara uyanlar (sari halka, ok)
        // gecici filtre aciksa (OverlayForm.AtlasOnly.cs) uyari adlarinin atlas isaretleri de kapali
        var alerts = !leagueOnly && query.Length == 0 && !this.AtlasOnlyOn ? Volatile.Read(ref this.alertNames) : Array.Empty<string>();
        var targets = leagueOnly ? Array.Empty<(int, int)>() : this.TargetArray();
        var tree = this.atlasTree;
        var routes = targets.Select(t => AtlasModel.Route(tree, t)).ToList();
        var onRoute = routes.SelectMany(r => r).Concat(targets).ToHashSet();
        var places = new Dictionary<(int, int), PointF>();
        var radius = this.atlasRing * size.Height / 1080f;
        var sought = new List<(AtlasReader.Node Node, PointF At)>();
        var supplies = this.supplyCells;
        var found = 0;

        // Dugum ogeleri (panele gore yerleri) ve uzak haritalarin modeli ucuncu karede bir okunuyor; ust zincir
        // (projector) her karede taze. Eskiden her karede yuzlerce dugum ayri ayri okunuyordu.
        if (!ReferenceEquals(built, this.atlasNodesFor))
        {
            this.atlasNodes.Clear();
            this.atlasNodesFor = built;
            this.atlasKnown = this.Atlas.All();
            this.atlasLoaded = built.Select(n => (n.X, n.Y)).ToHashSet();
            this.RefreshLeagueCastles();
        }

        var fresh = ++this.atlasFrame % 3 == 0;
        if (fresh) { this.UpdateAtlasModel(h, built, projector, size); }

        foreach (var node in built)
        {
            // bitirilen ve basarisiz olunan haritalar hic isaretlenmiyor (halka da ad da yok)
            if (node.Completed || node.Failed) { continue; }

            var cell = (node.X, node.Y);
            var match = AtlasModel.Matches(node, query);
            if (match) { found++; }
            var alert = alerts.Length > 0 && AlertMatch(node.Name, alerts);
            var league = AtlasModel.LeagueOf(node.Id);
            var supply = supplies.Contains(cell);
            if (leagueOnly && league == AtlasModel.League.None && !supply) { continue; }
            var castle = league == AtlasModel.League.Castle;
            // Player Hideout her zaman oduluyle (OverlayForm.AtlasHideouts.cs); gecici filtre acikken degil
            var hideout = !leagueOnly && !this.AtlasOnlyOn && AtlasHideout.IsHideout(node);
            var special = alert || castle || supply || hideout || onRoute.Contains(cell);
            var wanted = leagueOnly || (query.Length > 0 ? match : this.AtlasOnlyMatch(node) ?? this.atlasColoring);
            if (!wanted && !special) { continue; }

            // Modele gore ekrandan bir ekrandan fazla uzaktaki dugumun ogesi okunmuyor, yeri modelden: atlas buyudukce
            // (18.12.2026: 13.206 cocuk) kare maliyeti dugum sayisiyla buyumesin. Ok ve rota icin bu yer yetiyor.
            if (this.ModelPoint(size, cell) is { } guess && Screens(size, guess.X, guess.Y) > FarCullScreens)
            {
                places[cell] = guess;
                if (match || alert) { sought.Add((node, guess)); }
                continue;
            }

            if (!this.atlasNodes.TryGetValue(node.Element, out var element) || fresh)
            {
                if (UiFinder.Reread(h, node.Element) is not { } read) { this.atlasNodes.Remove(node.Element); continue; }
                element = read;
                this.atlasNodes[node.Element] = read;
            }

            if (projector.Center(element) is not { } c) { continue; }
            // Uzaktaki yuklu haritanin oyundaki yeri ters olabiliyor (kameranin arkasi): AtlasPlace o zaman modeli
            // kullaniyor (OverlayForm.AtlasWorld.cs).
            if (this.AtlasPlace(size, cell, c) is not { } point) { continue; }

            places[cell] = point;
            if (point.X < 0 || point.Y < 0 || point.X > size.Width || point.Y > size.Height)
            {
                if (match || alert) { sought.Add((node, point)); }
                continue;
            }

            if (!wanted && !alert && !castle && !supply && !hideout) { continue; }
            if (supply) { PaintSupplyMark(g, point, radius); }

            // lig dugumleri kendi renkleriyle (OverlayForm.AtlasLeague.cs); aranan ya da uyari olan normal cizimle
            if (!match && !alert && this.PaintLeagueNode(g, node, point, radius, wanted)) { continue; }

            var color = this.BiomeColor(node.Biome);
            g.DrawEllipse(AtlasPen(color, match ? 3f : 2f), point.X - radius, point.Y - radius, radius * 2, radius * 2);
            if (alert) { MarkAtlasNode(g, point, radius, AlertPointerColor); }
            else if (hideout) { MarkAtlasNode(g, point, radius, HideoutColor); }
            DrawAtlasText(g, node.Name, color, point.X, point.Y - radius - 17);
            if (hideout) { this.PaintHideoutReward(g, cell, point, point.Y + radius + (supply ? 24 : 4)); }
        }

        this.AddFarAtlasNodes(g, size, query, alerts, targets, places, sought, radius, ref found);
        this.PaintFarLeagueCastles(g, size, places, radius);

        // ustteki yazilar; ok etiketleri bunlara degmesin
        var taken = new List<RectangleF>();
        if (leagueOnly)
        {
            taken.Add(DrawAtlasText(g, $"League view ({this.LeagueKey & Keys.KeyCode} to leave)", Color.White, size.Width / 2f, 38));
        }
        else if (query.Length > 0)
        {
            var count = found == 0 ? "not found" : $"{found} found";
            taken.Add(DrawAtlasText(g, $"Search: {query} - {count}", Color.White, size.Width / 2f, 38));
        }

        this.PaintSuppliesHeader(g, size, taken.Count > 0 ? 60 : 38, taken);

        var pointers = new List<AtlasPointer>();
        if (targets.Length > 0) { this.PaintAtlasRoutes(g, size, targets, routes, places, radius, pointers, taken); }
        this.AddSoughtPointers(size, sought, targets, tree, query.Length > 0, pointers);
        PaintAtlasPointers(g, size, pointers, taken);
        if (!this.atlasPointersLogged && pointers.Count > 0)
        {
            this.atlasPointersLogged = true;
            CrashLog.Write("atlas oklari: " + string.Join("; ", pointers.Select(p => $"{p.Label} ({p.At.X:0}, {p.At.Y:0})")), null);
        }

        return true;
    }

    private Color BiomeColor(int biome) =>
        biome >= 0 && biome < this.biomeColors.Length ? this.biomeColors[biome] : Color.Gray;

    /// <summary>Koyu zeminli yazi; cizdigi kutuyu doner.</summary>
    private static RectangleF DrawAtlasText(Graphics g, string text, Color color, float centerX, float top)
    {
        var size = AtlasTextSize(g, text);
        var x = centerX - (size.Width / 2f);
        g.FillRectangle(AtlasBack, x, top, size.Width, size.Height);
        g.DrawString(text, AtlasFont, AtlasBrush(color), x, top);
        return new RectangleF(x, top, size.Width, size.Height);
    }

    private static SizeF AtlasTextSize(Graphics g, string text)
    {
        if (!AtlasTextSizes.TryGetValue(text, out var size))
        {
            if (AtlasTextSizes.Count > 4096) { AtlasTextSizes.Clear(); }
            size = g.MeasureString(text, AtlasFont);
            AtlasTextSizes[text] = size;
        }

        return size;
    }

    // Kalem, firca ve yazi boylari her karede yeniden yaratilmasin (cizim yalnizca arayuz is parcaciginda).
    private static readonly SolidBrush AtlasBack = new(Color.FromArgb(20, 20, 20));
    private static readonly Dictionary<string, SizeF> AtlasTextSizes = new();
    private static readonly Dictionary<int, SolidBrush> AtlasBrushes = new();
    private static readonly Dictionary<(int, float), Pen> AtlasPens = new();

    private static SolidBrush AtlasBrush(Color color)
    {
        if (!AtlasBrushes.TryGetValue(color.ToArgb(), out var brush))
        {
            brush = new SolidBrush(color);
            AtlasBrushes[color.ToArgb()] = brush;
        }

        return brush;
    }

    private static Pen AtlasPen(Color color, float width)
    {
        if (!AtlasPens.TryGetValue((color.ToArgb(), width), out var pen))
        {
            pen = new Pen(color, width);
            AtlasPens[(color.ToArgb(), width)] = pen;
        }

        return pen;
    }
}
