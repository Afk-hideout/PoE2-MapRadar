using System.Drawing.Drawing2D;

namespace Poe2Map;

/// <summary>
///     Lig mekanikleri (Ritual, Breach, Essence, Strongbox, Shrine...) haritada belirgin: renkli bir baklava ve adi.
///     Hangi simgenin cizilecegini ayar penceresindeki Mechanics sekmesi belirliyor (SetMechanicFilter).
///     Varlik listesi yarim saniyede bir geziliyor: uyanik VE uyuyan liste, cunku oyun gorulen nesneleri uyuyanda
///     tutuyor ve bu nesneler hareket etmiyor. Konum her karede okunuyor.
/// </summary>
internal sealed partial class OverlayForm
{
    private static readonly Font MechanicFont = new("Segoe UI", 10f, FontStyle.Bold);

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
        this.mechanicState.Clear();
        this.previousMechanics = new();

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
            var seen = new HashSet<string>(this.seenIcons);
            var enabled = this.mechanicEnabled;

            lock (this.mechanicCache)
            {
                foreach (var list in new[] { EntityReader.AwakeMap, EntityReader.SleepingMap })
                {
                    if (EntityReader.ReadMapHeader(h, area + list) is not { } header) { continue; }

                    foreach (var (id, entity) in EntityReader.WalkMap(h, header, 8000))
                    {
                        var key = (id, entity);
                        if (!this.mechanicCache.TryGetValue(key, out var info))
                        {
                            info = EntityReader.ReadInfo(h, entity);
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
                            if (enabled("ExpeditionMarker")) { found[markerRender] = ("ExpeditionMarker", marker); }
                            continue;
                        }

                        if (info is null || info.IsMonster ||
                            !info.Components.TryGetValue("MinimapIcon", out var icon) ||
                            !info.Components.TryGetValue("Render", out var render) ||
                            !EntityReader.OwnedBy(h, render, entity)) { continue; }

                        if (MechanicIcons.ReadId(h, icon) is not { } name) { continue; }

                        seen.Add(name);
                        if (!enabled(name)) { continue; }

                        // Kullanilmis: simge adi bitmis hale donduyse ya da shrine alindiysa haritadan siliniyor.
                        var taken = info.Components.TryGetValue("Shrine", out var shrine) && MechanicIcons.ShrineTaken(h, shrine);
                        var state = $"{name}|shrineAlindi={taken}";
                        if (!this.mechanicState.TryGetValue(render, out var before) || before != state)
                        {
                            this.mechanicState[render] = state;
                            if (before is not null) { CrashLog.Write($"mekanik durumu degisti: {before} -> {state}  ({System.IO.Path.GetFileName(info.Path)})", null); }
                        }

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

                        found[render] = (name, label);
                    }
                }
            }

            this.NameRitualAltars(h, unnamedAltars);
            if (this.ritualKind is { } learned)
            {
                foreach (var altar in unnamedAltars)
                {
                    if (found.TryGetValue(altar, out var entry)) { found[altar] = (entry.Id, learned); }
                }
            }

            // Birakilan / kullanilan nesne listeden dusebilir: yakindayken kaybolanlar gunluge yaziliyor.
            foreach (var gone in this.previousMechanics.Where(r => !found.ContainsKey(r)))
            {
                CrashLog.Write($"mekanik listeden dustu: {this.mechanicState.GetValueOrDefault(gone, "?")}", null);
            }

            this.previousMechanics = found.Keys.ToHashSet();
            this.seenIcons = seen.ToArray();
            this.mechanics = found.Select(p => (p.Key, p.Value.Id, p.Value.Label)).ToArray();

            var summary = string.Join(" ", found.Values.GroupBy(n => n.Label).OrderBy(g => g.Key).Select(g => $"{g.Key}x{g.Count()}"));
            if (summary != this.lastMechanicLog)
            {
                this.lastMechanicLog = summary;
                CrashLog.Write($"mekanikler: {found.Count} cizilir  {summary}", null);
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

    /// <summary>
    ///     Bir sunagin yazisi ("Contaminated Ritual Altar") yerde gorunur olunca tur ogrenilir ve o haritadaki BUTUN
    ///     sunaklara yazilir (kullanici: bir haritada farkli tur ritual olamaz). Tur, ilk sunaga yaklasilana kadar
    ///     bilinmiyor: yazi yalniz ekrandaki nesneler icin var.
    /// </summary>
    private void NameRitualAltars(IntPtr h, List<ulong> unnamed)
    {
        if (unnamed.Count == 0 || this.Player is not { } player || this.MapElement == 0 || DateTime.UtcNow < this.nextLabelSearch) { return; }
        this.nextLabelSearch = DateTime.UtcNow.AddSeconds(2);

        var near = new List<(ulong Render, double Distance)>();
        var buffer = new byte[8];
        foreach (var render in unnamed)
        {
            if (!EntityReader.Read(h, render + EntityReader.RenderPosition, buffer)) { continue; }
            var dx = BitConverter.ToSingle(buffer, 0) - player.X;
            var dy = BitConverter.ToSingle(buffer, 4) - player.Y;
            var distance = Math.Sqrt((dx * dx) + (dy * dy));
            if (distance < 3500) { near.Add((render, distance)); }
        }

        if (near.Count == 0) { return; }

        var texts = UiText.Find(h, this.MapElement, new System.Text.RegularExpressions.Regex(@"Ritual Altar\s*$"));
        var kinds = texts
            .Select(t => t.Replace("Ritual Altar", "", StringComparison.Ordinal).Trim())
            .Select(k => k.Length == 0 ? "Ritual" : $"{k} Ritual")
            .Distinct()
            .ToList();

        // Bir haritada butun sunaklar ayni turde: ilk gorulen tur haritadaki hepsinin adi olur.
        if (kinds.Count > 0 && this.ritualKind is null)
        {
            this.ritualKind = kinds[0];

            // Tur, uzaktan okunabilen bir seyle (sunagin modeli) eslesiyor mu diye: ogrenilen turle birlikte modeller yaziliyor.
            CrashLog.Write($"ritual turu ogrenildi: {kinds[0]}  sunak modelleri: {string.Join(", ", this.RitualModels(h).Distinct())}", null);
        }
    }

    /// <summary>Alandaki ritual nesnelerinin model adlari (Animated bileseni +0x190 -> yazi), tur ile karsilastirmak icin.</summary>
    private IEnumerable<string> RitualModels(IntPtr h)
    {
        lock (this.mechanicCache)
        {
            foreach (var info in this.mechanicCache.Values)
            {
                if (info is null || !info.Path.Contains("/Ritual/", StringComparison.Ordinal) ||
                    !info.Components.TryGetValue("Animated", out var animated)) { continue; }

                var pointer = new byte[8];
                if (!EntityReader.Read(h, animated + 0x190, pointer)) { continue; }
                var text = new byte[64];
                if (!EntityReader.Read(h, BitConverter.ToUInt64(pointer, 0), text)) { continue; }
                var s = System.Text.Encoding.ASCII.GetString(text).Split('\0')[0];
                if (s.Length > 3) { yield return $"{System.IO.Path.GetFileName(info.Path)}={s}"; }
            }
        }
    }

    private void PaintMechanics(PaintEventArgs e, Matrix transform)
    {
        var list = this.mechanics;
        var h = this.handle;
        if (list.Length == 0 || h == IntPtr.Zero) { return; }

        var points = new PointF[list.Length];
        var valid = new bool[list.Length];
        var buffer = new byte[8];
        for (var i = 0; i < list.Length; i++)
        {
            if (!EntityReader.Read(h, list[i].Render + EntityReader.RenderPosition, buffer)) { continue; }
            var x = BitConverter.ToSingle(buffer, 0);
            var y = BitConverter.ToSingle(buffer, 4);
            if (!float.IsFinite(x) || !float.IsFinite(y) || x <= 0 || y <= 0) { continue; }

            points[i] = new PointF((x / PlayerPos.UnitsPerCell) + this.MapOffsetX, (y / PlayerPos.UnitsPerCell) + this.MapOffsetY);
            valid[i] = true;
        }

        transform.TransformPoints(points);

        var g = e.Graphics;
        var saved = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.None;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.SingleBitPerPixelGridFit;

        for (var i = 0; i < list.Length; i++)
        {
            var p = points[i];
            if (!valid[i] || p.X < -20 || p.Y < -20 || p.X > this.ClientSize.Width + 20 || p.Y > this.ClientSize.Height + 20) { continue; }

            var rgb = MechanicIcons.Rgb(list[i].Id);
            var color = Color.FromArgb(255, (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
            const float r = 9f;
            var diamond = new[] { new PointF(p.X, p.Y - r), new PointF(p.X + r, p.Y), new PointF(p.X, p.Y + r), new PointF(p.X - r, p.Y) };
            using var fill = new SolidBrush(color);
            g.FillPolygon(fill, diamond);
            using var outline = new Pen(Color.FromArgb(20, 20, 20), 2f);
            g.DrawPolygon(outline, diamond);

            var text = list[i].Label;
            var size = g.MeasureString(text, MechanicFont);
            using var back = new SolidBrush(Color.FromArgb(20, 20, 20));
            g.FillRectangle(back, p.X - (size.Width / 2f), p.Y - r - size.Height - 1, size.Width, size.Height);
            g.DrawString(text, MechanicFont, fill, p.X - (size.Width / 2f), p.Y - r - size.Height - 1);
        }

        g.SmoothingMode = saved;
    }
}