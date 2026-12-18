using System.Drawing.Drawing2D;

namespace Poe2Map;

/// <summary>
///     Lig mekanikleri (Ritual, Breach, Essence, Strongbox, Shrine...) haritada belirgin: renkli bir baklava ve adi.
///     Hangi simgenin cizilecegini ayar penceresindeki Mechanics sekmesi belirliyor (SetMechanicFilter).
///     Varlik listesi yarim saniyede bir geziliyor: uyanik VE uyuyan liste, cunku oyun gorulen nesneleri uyuyanda
///     tutuyor ve bu nesneler hareket etmiyor. Konum her karede okunuyor.
///     Uyuyan liste buyuk (13.12.2026 MapTrenches: 33.700 varlik, tam gezinti 32 ms): iki saniyede bir TAMAMI geziliyor,
///     aradaki turlarda son gezinti kullaniliyor; gecen tur cizilen bir varlik iki listede de yoksa (uyanik listeden
///     uyuyana yeni gecti) uyuyan liste hemen yeniden geziliyor, isaret yanip sonmesin. Eskiden 8000 sinirliydi; genislik oncelikli gezinti agacin derin
///     katlarini (~%75) kaciriyordu ve oyuncudan ~2000 birim uzaklasip uyuyan listeye gecen Incursion kaidesi haritadan
///     dusuyordu. Mekanikle ilgisi olmayan varliklar onbellekte tek bir bos nesneyle tutuluyor.
/// </summary>
internal sealed partial class OverlayForm
{
    private static readonly Font MechanicFont = new("Segoe UI", 10f, FontStyle.Bold);
    private static readonly EntityReader.EntityInfo NotMechanic = new();
    private const int SleepingWalkMs = 2000;

    private readonly Dictionary<(uint Id, ulong Entity), EntityReader.EntityInfo?> mechanicCache = new();
    private System.Threading.Timer? mechanicTimer;
    private (ulong Render, string Id, string Label)[] mechanics = Array.Empty<(ulong, string, string)>();
    private volatile Func<string, bool> mechanicEnabled = _ => false;
    private volatile string[] seenIcons = Array.Empty<string>();
    private int mechanicRefreshing;
    private string? ritualKind; // bir haritada butun sunaklar ayni tur: ilk gorulen yazi hepsine uygulanir
    private readonly Dictionary<ulong, string> mechanicState = new();
    private HashSet<ulong> previousMechanics = new();
    private DateTime nextLabelSearch = DateTime.MinValue;
    private string lastMechanicLog = "";
    private List<(uint Id, ulong Entity)> sleepingNodes = new();
    private HashSet<ulong> sleepingSet = new();
    private HashSet<ulong> previousEntities = new();
    private DateTime nextSleepingWalk = DateTime.MinValue;

    /// <summary>Gorulen simge adlari (ayar penceresinin listesi icin).</summary>
    internal string[] SeenIconNames => this.seenIcons;

    internal void SetMechanicFilter(Func<string, bool> enabled)
    {
        this.mechanicEnabled = enabled;
        this.Invalidate();
    }

    private void ResetMechanics()
    {
        lock (this.mechanicCache) { this.mechanicCache.Clear(); }
        this.mechanics = Array.Empty<(ulong, string, string)>();
        this.lastMechanicLog = "";
        this.ritualKind = null;
        this.doneAltars.Clear();
        this.mechanicState.Clear();
        this.previousMechanics = new();
        this.sleepingNodes = new();
        this.sleepingSet = new();
        this.previousEntities = new();
        this.nextSleepingWalk = DateTime.MinValue;
        this.ResetIncursionSites();
        this.ResetSupplySites();

        this.mechanicTimer ??= new System.Threading.Timer(_ => this.RefreshMechanics(), null, 0, 500);
    }

    private void RefreshMechanics()
    {
        if (Interlocked.Exchange(ref this.mechanicRefreshing, 1) == 1) { return; }

        try
        {
            var h = this.handle;
            var area = this.areaBase;
            if (h == IntPtr.Zero || area == 0) { this.mechanics = Array.Empty<(ulong, string, string)>(); return; }

            var found = new Dictionary<ulong, (string Id, string Label)>();
            var unnamedAltars = new List<ulong>();
            var altarObjects = new List<(ulong Render, int? State)>();
            var altarIcons = new List<(ulong Render, string? Id)>();
            var pedestals = new List<(ulong Render, string? Id)>();
            var drawnEntities = new HashSet<ulong>();
            var seen = new HashSet<string>(this.seenIcons);
            var enabled = this.mechanicEnabled;

            lock (this.mechanicCache)
            {
                this.supplyChestsNow.Clear();
                this.SyncSupplyArea(h, area);
                var awake = EntityReader.ReadMapHeader(h, area + EntityReader.AwakeMap) is { } awakeHeader
                    ? EntityReader.WalkMap(h, awakeHeader, 8000)
                    : new List<(uint, ulong)>();
                var awakeSet = new HashSet<ulong>(awake.Select(n => n.Item2));
                var lost = this.previousEntities.Any(e => !awakeSet.Contains(e) && !this.sleepingSet.Contains(e));
                if (lost || DateTime.UtcNow >= this.nextSleepingWalk)
                {
                    this.nextSleepingWalk = DateTime.UtcNow.AddMilliseconds(SleepingWalkMs);
                    this.sleepingNodes = EntityReader.ReadMapHeader(h, area + EntityReader.SleepingMap) is { } sleepingHeader
                        ? EntityReader.WalkMap(h, sleepingHeader, 200000)
                        : new List<(uint, ulong)>();
                    this.sleepingSet = new HashSet<ulong>(this.sleepingNodes.Select(n => n.Entity));
                }

                foreach (var nodes in new[] { awake, this.sleepingNodes })
                {
                    foreach (var (id, entity) in nodes)
                    {
                        var key = (id, entity);
                        if (!this.mechanicCache.TryGetValue(key, out var info))
                        {
                            info = EntityReader.ReadInfo(h, entity);
                            this.NoteSupplyDoodad(h, id, entity, info); // Supply Chest dekoru (OverlayForm.SupplySites.cs)
                            if (info is not null && !MechanicCandidate(info)) { info = NotMechanic; }
                            this.mechanicCache[key] = info;
                        }

                        // Expedition isaretleri: tur ve sayi modelin adinda (chest 3, elite 2, monster 3...)
                        if (info is { IsMonster: false } &&
                            info.Path.EndsWith("/ExpeditionMarker", StringComparison.Ordinal) &&
                            info.Components.TryGetValue("Animated", out var animated) &&
                            info.Components.TryGetValue("Render", out var markerRender) &&
                            EntityReader.OwnedBy(h, markerRender, entity) &&
                            MechanicIcons.MarkerLabel(h, animated) is { } marker)
                        {
                            seen.Add("ExpeditionMarker");
                            if (enabled("ExpeditionMarker"))
                            {
                                found[markerRender] = ("ExpeditionMarker", marker);
                                drawnEntities.Add(entity);
                            }
                            continue;
                        }

                        // Conquerors Supply Chest: simgesi yoksa yolundan bulunuyor (OverlayForm.Supplies.cs).
                        if (info is not null && this.AddSupplyChest(h, entity, info, found, seen, enabled, drawnEntities)) { continue; }

                        // Ritual sunaginin kendisi: simgesi yok ama uzaktakiler de listede (OverlayForm.Rituals.cs).
                        if (info is { IsMonster: false } &&
                            info.Path.EndsWith(RitualAltarPath, StringComparison.Ordinal) &&
                            info.Components.TryGetValue("Render", out var altarRender) &&
                            EntityReader.OwnedBy(h, altarRender, entity))
                        {
                            seen.Add(RitualAltarIcon);
                            if (enabled(RitualAltarIcon))
                            {
                                altarObjects.Add((altarRender, RitualState(h, info)));
                                drawnEntities.Add(entity);
                            }
                            continue;
                        }

                        if (info is null || info.IsMonster ||
                            !info.Components.TryGetValue("MinimapIcon", out var icon) ||
                            !info.Components.TryGetValue("Render", out var render) ||
                            !EntityReader.OwnedBy(h, render, entity)) { continue; }

                        var iconId = MechanicIcons.ReadId(h, icon);
                        if (info.Path.Contains(RitualFolder, StringComparison.Ordinal)) { altarIcons.Add((render, iconId)); }
                        if (info.Path.EndsWith(IncursionPedestalPath, StringComparison.Ordinal)) { pedestals.Add((render, iconId)); }
                        if (iconId is not { } name) { continue; }

                        seen.Add(name);
                        if (!enabled(name)) { continue; }

                        // Kullanilmis: simge adi bitmis hale donduyse ya da shrine alindiysa haritadan siliniyor.
                        var taken = info.Components.TryGetValue("Shrine", out var shrine) && MechanicIcons.ShrineTaken(h, shrine);
                        var state = $"{name}|shrineAlindi={taken}{LeagueStateNote(h, name, info)}";
                        if (!this.mechanicState.TryGetValue(render, out var before) || before != state)
                        {
                            this.mechanicState[render] = state;
                            if (before is not null) { CrashLog.Write($"mekanik durumu degisti: {before} -> {state}  ({System.IO.Path.GetFileName(info.Path)})", null); }
                            else if (IsLeagueIcon(name)) { CrashLog.Write($"lig varligi: {state}  ({info.Path}){PositionNote(h, render)}", null); }
                        }

                        if (IsLeagueIcon(name) && IsSupplyChestPath(info.Path)) { this.NoteSupplyChestNow(h, render, RitualState(h, info) is > 0); }
                        if (MechanicIcons.LooksUsed(name) || taken) { continue; }

                        // Shrine: gorunen ad ("Meteoric Shrine"); okunamazsa "Shrine".
                        var label = name.StartsWith("Shrine", StringComparison.OrdinalIgnoreCase) && MechanicIcons.ReadDisplayName(h, render) is { } shown
                            ? shown
                            : MechanicIcons.Label(name);
                        if (name.StartsWith("RitualRune", StringComparison.OrdinalIgnoreCase))
                        {
                            // Sunagin turu ("Contaminated") varlikta yok, yerdeki yazisinda: asagida eslestiriliyor.
                            if (this.ritualKind is { } kind) { label = kind; }
                            else { unnamedAltars.Add(render); }
                        }

                        // Expedition tasi: soket sayisi, "Expedition 4" (OverlayForm.Runeshape.cs)
                        if (name == ActiveStoneIcon && StoneSockets(h, info) is { } sockets) { label = $"Expedition {sockets}"; }

                        if (IsLeagueIcon(name) && IsSupplyChestPath(info.Path)) { label = SupplyChestLabel; }
                        found[render] = (name, label);
                        drawnEntities.Add(entity);
                    }
                }
            }

            this.AddRitualAltars(h, altarObjects, altarIcons, found, unnamedAltars);
            var spots = this.IncursionSpots(h, area, pedestals, found, seen, enabled);
            spots = this.AddSupplySites(h, spots, seen, enabled);
            this.NameRitualAltars(h, unnamedAltars);
            if (this.ritualKind is { } learned)
            {
                foreach (var altar in unnamedAltars)
                {
                    if (found.TryGetValue(altar, out var entry)) { found[altar] = (entry.Id, learned); }
                }
            }

            // Birakilan / kullanilan nesne listeden dusebilir: yakindayken kaybolanlar gunluge yaziliyor.
            foreach (var gone in this.previousMechanics.Where(r => !found.ContainsKey(r) && !this.doneAltars.Contains(r)))
            {
                CrashLog.Write($"mekanik listeden dustu: {this.mechanicState.GetValueOrDefault(gone, "?")}", null);
            }

            this.previousMechanics = found.Keys.ToHashSet();
            this.previousEntities = drawnEntities;
            this.seenIcons = seen.ToArray();
            this.mechanics = found.Select(p => (p.Key, p.Value.Id, p.Value.Label)).ToArray();
            this.mechanicSpots = spots;

            var labels = found.Values.Select(v => v.Label).Concat(spots.Select(s => s.Label));
            var summary = string.Join(" ", labels.GroupBy(l => l).OrderBy(g => g.Key).Select(g => $"{g.Key}x{g.Count()}"));
            if (summary != this.lastMechanicLog)
            {
                this.lastMechanicLog = summary;
                CrashLog.Write($"mekanikler: {found.Count + spots.Length} cizilir  {summary}", null);
            }
        }
        catch (Exception ex)
        {
            CrashLog.Write("mekanik okuma", ex);
        }
        finally
        {
            Interlocked.Exchange(ref this.mechanicRefreshing, 0);
        }
    }

    /// <summary>Mekanik olarak cizilebilecek varlik: simgeli, Expedition isareti ya da ritual nesnesi; canavar degil.</summary>
    private static bool MechanicCandidate(EntityReader.EntityInfo info) =>
        !info.IsMonster &&
        (info.Components.ContainsKey("MinimapIcon") ||
         info.Path.EndsWith("/ExpeditionMarker", StringComparison.Ordinal) ||
         info.Path.Contains(RitualFolder, StringComparison.Ordinal) ||
         IsSupplyChestPath(info.Path));

    private void PaintMechanics(PaintEventArgs e, Matrix transform)
    {
        var list = this.mechanics;
        var spots = this.mechanicSpots;
        var h = this.handle;
        if ((list.Length == 0 && spots.Length == 0) || h == IntPtr.Zero) { return; }

        // Varliga bagli isaretlerin konumu her karede okunuyor; sabit yerler (Incursion karolari) listenin sonunda.
        var count = list.Length + spots.Length;
        var points = new PointF[count];
        var valid = new bool[count];
        var ids = new string[count];
        var labels = new string[count];
        var extras = new string[]?[count];
        var buffer = new byte[8];
        for (var i = 0; i < list.Length; i++)
        {
            ids[i] = list[i].Id;
            labels[i] = list[i].Label;
            if (list[i].Id == ActiveStoneIcon) { extras[i] = this.StoneLines(list[i].Render); }
            if (!EntityReader.Read(h, list[i].Render + EntityReader.RenderPosition, buffer)) { continue; }
            var x = BitConverter.ToSingle(buffer, 0);
            var y = BitConverter.ToSingle(buffer, 4);
            if (!float.IsFinite(x) || !float.IsFinite(y) || x <= 0 || y <= 0) { continue; }

            points[i] = new PointF((x / PlayerPos.UnitsPerCell) + this.MapOffsetX, (y / PlayerPos.UnitsPerCell) + this.MapOffsetY);
            valid[i] = true;
        }

        for (var j = 0; j < spots.Length; j++)
        {
            var i = list.Length + j;
            ids[i] = spots[j].Id;
            labels[i] = spots[j].Label;
            points[i] = new PointF((spots[j].X / PlayerPos.UnitsPerCell) + this.MapOffsetX, (spots[j].Y / PlayerPos.UnitsPerCell) + this.MapOffsetY);
            valid[i] = true;
        }

        transform.TransformPoints(points);

        var g = e.Graphics;
        var saved = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.None;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.SingleBitPerPixelGridFit;

        for (var i = 0; i < count; i++)
        {
            var p = points[i];
            if (!valid[i] || p.X < -20 || p.Y < -20 || p.X > this.ClientSize.Width + 20 || p.Y > this.ClientSize.Height + 20) { continue; }

            var rgb = MechanicIcons.Rgb(ids[i]);
            var color = Color.FromArgb(255, (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
            const float r = 9f;
            var diamond = new[] { new PointF(p.X, p.Y - r), new PointF(p.X + r, p.Y), new PointF(p.X, p.Y + r), new PointF(p.X - r, p.Y) };
            using var fill = new SolidBrush(color);
            g.FillPolygon(fill, diamond);
            using var outline = new Pen(Color.FromArgb(20, 20, 20), 2f);
            g.DrawPolygon(outline, diamond);

            var text = labels[i];
            var size = g.MeasureString(text, MechanicFont);
            using var back = new SolidBrush(Color.FromArgb(20, 20, 20));
            g.FillRectangle(back, p.X - (size.Width / 2f), p.Y - r - size.Height - 1, size.Width, size.Height);
            g.DrawString(text, MechanicFont, fill, p.X - (size.Width / 2f), p.Y - r - size.Height - 1);

            // Expedition tasi: acildiginda sunulan secenekler fiyatlariyla, en degerlisi ustte altin renkli,
            // "Expedition" yazisinin ustunde (OverlayForm.Runeshape.cs)
            if (extras[i] is { Length: > 0 } extra)
            {
                var lineHeight = size.Height;
                var top = p.Y - r - size.Height - 2 - (extra.Length * lineHeight);
                using var gold = new SolidBrush(Color.FromArgb(255, 215, 0));
                using var other = new SolidBrush(Color.FromArgb(230, 230, 230));
                for (var k = 0; k < extra.Length; k++)
                {
                    var lineSize = g.MeasureString(extra[k], MechanicFont);
                    var y = top + (k * lineHeight);
                    g.FillRectangle(back, p.X - (lineSize.Width / 2f), y, lineSize.Width, lineHeight);
                    g.DrawString(extra[k], MechanicFont, k == 0 ? gold : other, p.X - (lineSize.Width / 2f), y);
                }
            }
        }

        g.SmoothingMode = saved;
    }
}