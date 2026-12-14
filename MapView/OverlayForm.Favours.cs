using System.Drawing.Drawing2D;

namespace Poe2Map;

/// <summary>
///     Ritual "Favours" (odul) penceresindeki esyalarin fiyati, hucrenin ustune. 06.12.2026; yol Simulacrum notlarindan
///     (RitualAltarHelper FavourReader.cs): pencere = basligi "Favours" olan ogenin ebeveyni (canli: [1][75]); odul
///     izgarasi = cocuklari esya tutan cocuk; her hucrede esya isaretcisi hucre +0x4E0 (arayuz ogesinin 0x3A0'lik
///     okuma penceresinin DISINDA - bu yuzden ilk taramada gorunmemisti). Esya ayni yer esyasi gibi okunuyor (Base
///     +0x10 -> +0x30 ad, Mods +0x94 nadirlik, RenderItem +0x28 unique resmi) ve ayni fiyat listesine bakiliyor.
///     Pencere basligi arayuz agacinin ilk dort kademesinde aranir (ucuz); pencere bulununca adresi tutulur.
/// </summary>
internal sealed partial class OverlayForm
{
    private const int FavourTileItem = 0x4E0;

    private static readonly Font FavourFont = new("Segoe UI", 10f, FontStyle.Bold);

    private string lastFavourLog = "";
    private ulong uiRoot;
    private ulong favourWindow;
    private DateTime nextFavourSearch = DateTime.MinValue;
    private (ulong Tile, string Text, bool Good)[] favours = Array.Empty<(ulong, string, bool)>();

    private void RefreshFavours()
    {
        try
        {
            var h = this.handle;
            var style = this.lootStyle;
            if (!style.Enabled || h == IntPtr.Zero || this.MapElement == 0)
            {
                this.favours = Array.Empty<(ulong, string, bool)>();
                this.favourWindow = 0;
                return;
            }

            if (!this.FavourWindowStillOpen(h) && DateTime.UtcNow >= this.nextFavourSearch)
            {
                this.nextFavourSearch = DateTime.UtcNow.AddSeconds(1.5);
                // Kok her aramada tazelenir: oyun arayuz agacini yeniden kurunca eski kok olu bir agaca bakiyordu
                // (2026-12-13: kok 329467A2C10 -> 327AB572C90, pencere hic bulunmadi).
                this.uiRoot = UiText.Root(h, this.MapElement);
                this.favourWindow = this.FindFavourWindow(h);
            }

            if (!this.FavourWindowStillOpen(h))
            {
                this.favours = Array.Empty<(ulong, string, bool)>();
                return;
            }

            var limit = style.Threshold / LootPrices.PerDivine(style.Unit);
            var found = new List<(ulong, string, bool)>();
            foreach (var group in AtlasReader.Children(h, this.favourWindow))
            {
                if (UiFinder.Reread(h, group) is not { Visible: true }) { continue; }

                foreach (var tile in AtlasReader.Children(h, group))
                {
                    if (UiFinder.Reread(h, tile) is not { Visible: true }) { continue; }

                    var item = PlayerChain.ReadPointer(h, tile + FavourTileItem);
                    if (!PlayerChain.LooksLikePointer(item) ||
                        EntityReader.ReadInfo(h, item, anyFlag: true) is not { } info ||
                        !info.Path.StartsWith("Metadata/Items", StringComparison.Ordinal) ||
                        !info.Components.TryGetValue("Base", out var baseComponent) ||
                        ReadText(h, PlayerChain.ReadPointer(h, PlayerChain.ReadPointer(h, baseComponent + 0x10) + 0x30)) is not { } name)
                    {
                        continue;
                    }

                    found.Add((tile, this.FavourPrice(h, info, name, style, limit, out var good), good));
                }
            }

            this.favours = found.ToArray();

            var log = string.Join(", ", found.Select(f => f.Item2));
            if (log != this.lastFavourLog)
            {
                this.lastFavourLog = log;
                CrashLog.Write($"favour fiyatlari ({found.Count} hucre): {log}", null);
            }
        }
        catch (Exception ex)
        {
            CrashLog.Write("favour okuma", ex);
        }
    }

    private bool FavourWindowStillOpen(IntPtr h) =>
        this.favourWindow != 0 && UiFinder.Reread(h, this.favourWindow) is { Visible: true } &&
        AtlasReader.Children(h, this.favourWindow).Any(c => UiText.TextAt(h, c)?.Trim() == "Favours");

    /// <summary>Basligi "Favours" olan gorunur ogenin ebeveyni; arayuz agacinin ilk dort kademesinde.</summary>
    private ulong FindFavourWindow(IntPtr h)
    {
        var queue = new Queue<(ulong, int)>();
        var seen = new HashSet<ulong> { this.uiRoot };
        queue.Enqueue((this.uiRoot, 0));
        while (queue.Count > 0 && seen.Count < 20000)
        {
            var (at, depth) = queue.Dequeue();
            if (depth > 0 && UiText.TextAt(h, at)?.Trim() == "Favours" && UiFinder.Reread(h, at) is { Visible: true } e && e.ParentPtr != 0 &&
                UiFinder.Reread(h, e.ParentPtr) is { Visible: true })
            {
                return e.ParentPtr;
            }

            if (depth >= 4) { continue; }
            foreach (var child in AtlasReader.Children(h, at))
            {
                if (seen.Add(child)) { queue.Enqueue((child, depth + 1)); }
            }
        }

        return 0;
    }

    private string FavourPrice(IntPtr h, EntityReader.EntityInfo item, string name, LootStyle style, double limit, out bool good)
    {
        good = false;
        var rarity = item.Components.TryGetValue("Mods", out var mods) ? Int32At(h, mods + 0x94) : -1;
        double? each;
        if (rarity == 3)
        {
            var art = item.Components.TryGetValue("RenderItem", out var renderItem) ? ReadText(h, PlayerChain.ReadPointer(h, renderItem + 0x28)) : null;
            // Yerdeki unique'teki gibi once resim dosyasiyla (OverlayForm.Loot.cs), yoksa resimden turetilen adla.
            each = art is null ? null
                : LootPrices.UniqueByArt(LootPrices.ArtFile(art), name)?.Divine
                  ?? (art.Contains("/Uniques/", StringComparison.Ordinal) ? LootPrices.UniqueDivine(NameFromArt(art), name) : null);
        }
        else
        {
            var variant = rarity switch { 0 => "Normal", 1 => "Magic", 2 => "Rare", _ => null };
            each = variant is null ? null : LootPrices.Divine($"{name}|{variant}");
            each ??= LootPrices.Divine(name);
        }

        if (each is not { } price) { return "?"; }

        good = price >= limit;
        return $"{price * LootPrices.PerDivine(style.Unit):0.##} {UnitName(style.Unit)}";
    }

    /// <summary>Odul hucrelerinin fiyatlarini cizer; cizecek bir sey varsa true.</summary>
    private bool PaintFavours(PaintEventArgs e)
    {
        var list = this.favours;
        var h = this.handle;
        if (list.Length == 0 || h == IntPtr.Zero) { return false; }

        var g = e.Graphics;
        var saved = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.None;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.SingleBitPerPixelGridFit;
        using var back = new SolidBrush(Color.FromArgb(20, 20, 20));
        using var gold = new SolidBrush(Color.FromArgb(255, 215, 0));
        using var green = new SolidBrush(Color.FromArgb(90, 255, 90));
        using var gray = new SolidBrush(Color.FromArgb(170, 170, 170));

        foreach (var (tile, text, good) in list)
        {
            if (UiFinder.ElementPosition(h, tile, this.ClientSize.Width, this.ClientSize.Height) is not { } p) { continue; }

            var size = g.MeasureString(text, FavourFont);
            g.FillRectangle(back, p.X + 2, p.Y + 2, size.Width, size.Height);
            g.DrawString(text, FavourFont, text == "?" ? gray : good ? green : gold, p.X + 2, p.Y + 2);
        }

        g.SmoothingMode = saved;
        return true;
    }
}
