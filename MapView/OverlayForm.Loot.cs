using System.Drawing.Drawing2D;

namespace Poe2Map;

/// <summary>
///     Yerdeki esyalar: degeri esigin ustundeyse adi ve fiyati haritada yazilir. 06.12.2026 canli dogrulandi:
///
///         WorldItem varligi, WorldItem bileseni +0x28 -> esya varligi
///         esya Base bileseni +0x10 -> kayit, kayit +0x30 -> gorunen ad (UTF-16 isaretci): "Greater Iron Rune"
///         esya Stack bileseni +0x18 -> adet (yalniz 1 adetlik esyada goruldu)
///         esya Mods bileseni +0x94 -> nadirlik (0 normal, 1 magic, 2 rare, 3 unique)
///         esya RenderItem bileseni +0x28 -> resim yolu (UTF-16): unique'te ".../Uniques/Shankgonne.dds", yani
///             tanimlanmamis unique'in adi (oyun gercek adi bellege yazmiyor, resim adi yetiyor)
///
///     Fiyat: LootPrices (poe.ninja). Unique'lerin fiyati yok, yalniz adi yazilir. Yarim saniyede bir uyanik liste
///     geziliyor; yer esyasi hareket etmedigi icin konum her karede okunuyor.
/// </summary>
internal sealed partial class OverlayForm
{
    internal sealed record LootStyle(bool Enabled, double Threshold, string Unit, bool Uniques);

    private static readonly Font LootFont = new("Segoe UI", 9f, FontStyle.Bold);

    private volatile LootStyle lootStyle = new(false, 1, "divine", true);
    private readonly Dictionary<(uint Id, ulong Entity), EntityReader.EntityInfo?> lootCache = new();
    private System.Threading.Timer? lootTimer;
    private (ulong Render, string Text, bool Unique, bool Watched)[] loots = Array.Empty<(ulong, string, bool, bool)>();
    private int lootRefreshing;
    private string lastLootLog = "";

    internal void SetLootStyle(LootStyle style)
    {
        this.lootStyle = style;
        this.Invalidate();
    }

    private void ResetLoot()
    {
        lock (this.lootCache) { this.lootCache.Clear(); }
        this.loots = Array.Empty<(ulong, string, bool, bool)>();
        this.lootRoutes = new();
        this.lootTimer ??= new System.Threading.Timer(_ => { this.RefreshFavours(); this.RefreshLoot(); }, null, 0, 500);
    }

    private void RefreshLoot()
    {
        if (Interlocked.Exchange(ref this.lootRefreshing, 1) == 1) { return; }

        try
        {
            var h = this.handle;
            var area = this.areaBase;
            var style = this.lootStyle;
            if (!style.Enabled || h == IntPtr.Zero || area == 0 ||
                EntityReader.ReadMapHeader(h, area + EntityReader.AwakeMap) is not { } header)
            {
                this.loots = Array.Empty<(ulong, string, bool, bool)>();
                return;
            }

            var limit = style.Threshold / LootPrices.PerDivine(style.Unit);
            var found = new List<(ulong, string, bool, bool)>();
            var watch = this.lootWatch;
            var unmatched = new HashSet<string>();

            lock (this.lootCache)
            {
                foreach (var (id, entity) in EntityReader.WalkMap(h, header, 8000))
                {
                    var key = (id, entity);
                    if (!this.lootCache.TryGetValue(key, out var info) || info is null)
                    {
                        // Okunamayan (null) kayit onbellekte kalmasin: yeni dusen esya yarim okunmus olabiliyor.
                        info = EntityReader.ReadInfo(h, entity);
                        this.lootCache[key] = info;
                    }

                    if (info is null || !info.Components.TryGetValue("WorldItem", out var world) ||
                        !info.Components.TryGetValue("Render", out var render) ||
                        EntityReader.ReadInfo(h, PlayerChain.ReadPointer(h, world + 0x28), anyFlag: true) is not { } item ||
                        !item.Components.TryGetValue("Base", out var baseComponent) ||
                        ReadText(h, PlayerChain.ReadPointer(h, PlayerChain.ReadPointer(h, baseComponent + 0x10) + 0x30)) is not { } name)
                    {
                        continue;
                    }

                    if (item.Path.Contains("GoldCoin", StringComparison.Ordinal)) { continue; }

                    // Unique: tanimlanmamis olsa da resim adi unique'in adi.
                    var rarity = item.Components.TryGetValue("Mods", out var mods) ? Int32At(h, mods + 0x94) : -1;
                    if (rarity == 3)
                    {
                        var art = item.Components.TryGetValue("RenderItem", out var renderItem)
                            ? ReadText(h, PlayerChain.ReadPointer(h, renderItem + 0x28))
                            : null;
                        var unique = art is not null && art.Contains("/Uniques/", StringComparison.Ordinal) ? NameFromArt(art) : "Unique";

                        // Izleme listesindeki unique: fiyata ve kutulara bakilmadan her zaman, kareli ve yolla.
                        var watched = watch.Any(w => unique.Contains(w, StringComparison.OrdinalIgnoreCase));

                        // Fiyati varsa esige uyar; fiyati yoksa (ya da esigin altindaysa) "her zaman goster" kutusu belirler.
                        if (LootPrices.UniqueDivine(unique, name) is { } price)
                        {
                            if (price >= limit || style.Uniques || watched)
                            {
                                found.Add((render, $"{unique}  ({name})  {price * LootPrices.PerDivine(style.Unit):0.##} {UnitName(style.Unit)}", true, watched));
                            }
                        }
                        else if (style.Uniques || watched)
                        {
                            found.Add((render, $"{unique}  ({name})", true, watched));
                        }

                        continue;
                    }

                    // Tabletlerin fiyati nadirlige gore degisiyor ("Ritual Tablet|Rare"): once o, yoksa duz ad.
                    var variant = rarity switch { 0 => "Normal", 1 => "Magic", 2 => "Rare", _ => null };
                    var listed = variant is null ? null : LootPrices.Divine($"{name}|{variant}");
                    listed ??= LootPrices.Divine(name);
                    if (listed is not { } each) { unmatched.Add(name); continue; }

                    var stack = item.Components.TryGetValue("Stack", out var stackComponent) ? Math.Max(1, Int32At(h, stackComponent + 0x18)) : 1;
                    var total = each * stack;
                    if (total < limit) { continue; }

                    var shown = total * LootPrices.PerDivine(style.Unit);
                    found.Add((render, $"{name}{(stack > 1 ? $" x{stack}" : "")}  {shown:0.##} {UnitName(style.Unit)}", false, false));
                }
            }

            this.loots = found.ToArray();
            this.BuildLootRoutes(h, found.Where(f => f.Item4).Select(f => f.Item1).ToList());

            var log = $"{found.Count} yerde, eslesmeyen: {string.Join(", ", unmatched.Take(8))}";
            if (log != this.lastLootLog)
            {
                this.lastLootLog = log;
                CrashLog.Write("loot: " + log, null);
            }
        }
        catch (Exception ex)
        {
            CrashLog.Write("loot okuma", ex);
        }
        finally
        {
            Interlocked.Exchange(ref this.lootRefreshing, 0);
        }
    }

    private static string UnitName(string unit) => unit switch { "chaos" => "chaos", "exalted" => "ex", _ => "div" };

    private static int Int32At(IntPtr h, ulong address)
    {
        var b = new byte[4];
        return EntityReader.Read(h, address, b) ? BitConverter.ToInt32(b, 0) : 0;
    }

    private static string? ReadText(IntPtr h, ulong address)
    {
        var raw = new byte[0x100];
        if (!PlayerChain.LooksLikePointer(address) || !EntityReader.Read(h, address, raw)) { return null; }

        var s = System.Text.Encoding.Unicode.GetString(raw);
        var end = s.IndexOf('\0');
        if (end >= 0) { s = s[..end]; }
        return s.Length >= 2 && s.All(c => c >= 0x20 && c < 0x250) ? s : null;
    }

    /// <summary>".../Uniques/TitanrotCataphract.dds" -> "Titanrot Cataphract".</summary>
    private static string NameFromArt(string art)
    {
        var file = art[(art.LastIndexOf('/') + 1)..];
        var dot = file.LastIndexOf('.');
        if (dot > 0) { file = file[..dot]; }

        var name = new System.Text.StringBuilder(file.Length + 6);
        for (var i = 0; i < file.Length; i++)
        {
            var c = file[i];
            if (i > 0 && char.IsUpper(c) && (char.IsLower(file[i - 1]) || (i + 1 < file.Length && char.IsLower(file[i + 1]) && char.IsUpper(file[i - 1]))))
            {
                name.Append(' ');
            }

            name.Append(c == '_' ? ' ' : c);
        }

        return name.ToString().Trim();
    }

    private void PaintLoot(PaintEventArgs e, Matrix transform)
    {
        var list = this.loots;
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
        using var back = new SolidBrush(Color.FromArgb(20, 20, 20));
        using var gold = new SolidBrush(Color.FromArgb(255, 215, 0));
        using var brown = new SolidBrush(Color.FromArgb(230, 140, 60));

        this.PaintLootRoutes(g, transform, list.Where(l => l.Watched).Select(l => l.Render));

        for (var i = 0; i < list.Length; i++)
        {
            var p = points[i];
            if (!valid[i] || p.X < -20 || p.Y < -20 || p.X > this.ClientSize.Width + 20 || p.Y > this.ClientSize.Height + 20) { continue; }

            var brush = list[i].Unique ? brown : gold;
            g.FillRectangle(brush, p.X - 3, p.Y - 3, 7, 7);
            var size = g.MeasureString(list[i].Text, LootFont);
            g.FillRectangle(back, p.X - (size.Width / 2f), p.Y - 5 - size.Height, size.Width, size.Height);
            g.DrawString(list[i].Text, LootFont, brush, p.X - (size.Width / 2f), p.Y - 5 - size.Height);

            // Izlenen unique: etiket kare icinde.
            if (list[i].Watched)
            {
                using var frame = new Pen(Color.FromArgb(255, 60, 60), 2f);
                g.DrawRectangle(frame, p.X - (size.Width / 2f) - 3, p.Y - 5 - size.Height - 3, size.Width + 6, size.Height + 6);
            }
        }

        g.SmoothingMode = saved;
    }
}
