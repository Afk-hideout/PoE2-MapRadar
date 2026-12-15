using System.Drawing.Drawing2D;
using System.Text.RegularExpressions;

namespace Poe2Map;

/// <summary>
///     Expedition (1.0) taslari: tas acilinca oyun "Runeshape Combinations" penceresini aciyor; 323 birlesimin
///     birkacini sunuyor, oyuncu birini seciyor. Canli 16.12.2026 (MapPlantation): baslik yazili ogenin dedesi
///     pencere; birlesimler penceredeki en kalabalik listenin (323 cocuk) cocuklari, yalnizca sunulanlar gorunur;
///     satirin icinde odul yazisi ("1x Greater Orb of Transmutation", "Uncut Skill Gem"). Her satirin yanina fiyat
///     yaziliyor, en degerlisi isaretleniyor. Acilan tasin (oyuncuya en yakin etkin tas) secenekleri haritadaki
///     "Expedition" yazisinin ustune de yaziliyor, yalnizca pencere acikken (kullanici istegi 16.12.2026: pencere
///     kapaninca ekranda fiyat kalmasin). Sunulanlar tas
///     acilmadan bellekte bulunamadi (tasin bilesenlerinde odul yazisi yok).
/// </summary>
internal sealed partial class OverlayForm
{
    private const string RuneshapeTitle = "Runeshape Combinations";
    internal const string ActiveStoneIcon = "Expedition2RemnantActive";

    private static readonly Regex RuneshapeCount = new(@"^(\d+)x\s+(.+)$", RegexOptions.Compiled);
    private static readonly Font RuneshapeFont = new("Segoe UI", 10f, FontStyle.Bold);

    private ulong runeshapeWindow;
    private ulong runeshapeList;
    private DateTime nextRuneshapeSearch = DateTime.MinValue;
    private (ulong Row, string Text, bool Best)[] runeshapeRows = Array.Empty<(ulong, string, bool)>();
    private readonly Dictionary<ulong, string[]> stoneBest = new();
    private volatile Dictionary<ulong, string[]> stoneBestView = new();
    private ulong runeshapeStone;
    private string lastRuneshapeLog = "";

    /// <summary>
    ///     Haritadaki tasin "Expedition" yazisinin ustune yazilacaklar: yalnizca o tasin penceresi acikken, butun
    ///     secenekler (en degerlisi ilk); pencere kapaliyken null.
    /// </summary>
    private string[]? StoneLines(ulong render)
    {
        if (render != Volatile.Read(ref this.runeshapeStone) || this.runeshapeRows.Length == 0) { return null; }
        return this.stoneBestView.TryGetValue(render, out var lines) && lines.Length > 0 ? lines : null;
    }

    /// <summary>Zamanlayici izleginde (yarim saniyede bir): pencere aciksa sunulan birlesimler ve fiyatlari.</summary>
    private void RefreshRuneshape()
    {
        try
        {
            var h = this.handle;
            var style = this.lootStyle;
            var stones = this.mechanics.Where(m => m.Id == ActiveStoneIcon).ToArray();
            if (!style.Enabled || h == IntPtr.Zero || this.MapElement == 0 || (stones.Length == 0 && this.runeshapeWindow == 0))
            {
                this.runeshapeRows = Array.Empty<(ulong, string, bool)>();
                Volatile.Write(ref this.runeshapeStone, 0UL);
                return;
            }

            if (!this.RuneshapeStillOpen(h) && DateTime.UtcNow >= this.nextRuneshapeSearch)
            {
                this.nextRuneshapeSearch = DateTime.UtcNow.AddSeconds(1);
                (this.runeshapeWindow, this.runeshapeList) = FindRuneshapeWindow(h, UiText.Root(h, this.MapElement));
            }

            if (!this.RuneshapeStillOpen(h))
            {
                this.runeshapeRows = Array.Empty<(ulong, string, bool)>();
                Volatile.Write(ref this.runeshapeStone, 0UL);
                return;
            }

            var rows = new List<(ulong Row, string Name, double? Price)>();
            foreach (var row in AtlasReader.Children(h, this.runeshapeList))
            {
                if (UiFinder.Reread(h, row) is not { Visible: true } || RowText(h, row, 0) is not { } text) { continue; }
                rows.Add((row, text, RuneshapePrice(text)));
            }

            var best = rows.Where(r => r.Price is not null).OrderByDescending(r => r.Price).FirstOrDefault();
            string Shown(double? price) => price is { } p ? $"{p * LootPrices.PerDivine(style.Unit):0.##} {UnitName(style.Unit)}" : "?";
            this.runeshapeRows = rows.Select(r => (r.Row, Shown(r.Price), best.Row != 0 && r.Row == best.Row)).ToArray();

            if (best.Row != 0 && this.Player is { } player && NearestStone(h, stones, player) is { } stone)
            {
                this.stoneBest[stone] = rows.OrderByDescending(r => r.Price ?? -1).Select(r => $"{r.Name}: {Shown(r.Price)}").ToArray();
                this.stoneBestView = new Dictionary<ulong, string[]>(this.stoneBest);
                Volatile.Write(ref this.runeshapeStone, stone);
            }

            var log = string.Join(", ", rows.Select(r => $"{r.Name} ({Shown(r.Price)})"));
            if (log != this.lastRuneshapeLog)
            {
                this.lastRuneshapeLog = log;
                CrashLog.Write($"runeshape secenekleri: {log}; en degerli: {(best.Row != 0 ? best.Name : "-")}", null);
            }
        }
        catch (Exception ex)
        {
            CrashLog.Write("runeshape okuma", ex);
        }
    }

    private bool RuneshapeStillOpen(IntPtr h) =>
        this.runeshapeWindow != 0 && UiFinder.Reread(h, this.runeshapeWindow) is { Visible: true } &&
        UiFinder.Reread(h, this.runeshapeList) is { Visible: true } && AtlasReader.Children(h, this.runeshapeList).Count >= 20;

    /// <summary>Gorunur agacta basligi arar; pencere = basligin dedesi, liste = pencerenin en kalabalik alt ogesi.</summary>
    private static (ulong Window, ulong List) FindRuneshapeWindow(IntPtr h, ulong root)
    {
        var queue = new Queue<(ulong, int)>();
        var seen = new HashSet<ulong> { root };
        queue.Enqueue((root, 0));
        while (queue.Count > 0 && seen.Count < 8000)
        {
            var (at, depth) = queue.Dequeue();
            if (UiFinder.Reread(h, at) is not { Visible: true } element) { continue; }
            if (depth > 0 && UiText.TextAt(h, at)?.Trim() == RuneshapeTitle && element.ParentPtr != 0 &&
                UiFinder.Reread(h, element.ParentPtr) is { ParentPtr: not 0 } parent)
            {
                var window = parent.ParentPtr;
                return CrowdedChild(h, window, 0) is { } list ? (window, list) : (0, 0);
            }

            if (depth >= 10) { continue; }
            foreach (var child in AtlasReader.Children(h, at))
            {
                if (seen.Add(child)) { queue.Enqueue((child, depth + 1)); }
            }
        }

        return (0, 0);
    }

    /// <summary>En cok cocugu olan alt oge (en az 20); dort kademe derine kadar.</summary>
    private static ulong? CrowdedChild(IntPtr h, ulong at, int depth)
    {
        ulong? best = null;
        var most = 19;
        foreach (var child in AtlasReader.Children(h, at))
        {
            var count = AtlasReader.Children(h, child).Count;
            if (count > most) { best = child; most = count; }
            if (depth < 3 && CrowdedChild(h, child, depth + 1) is { } deeper && AtlasReader.Children(h, deeper).Count > most)
            {
                best = deeper;
                most = AtlasReader.Children(h, deeper).Count;
            }
        }

        return best;
    }

    /// <summary>Satirin (ya da icindeki ilk ogenin) yazisi.</summary>
    private static string? RowText(IntPtr h, ulong at, int depth)
    {
        if (UiText.TextAt(h, at)?.Trim() is { Length: > 0 } text && text.Any(char.IsLetter)) { return text; }
        if (depth >= 3) { return null; }
        foreach (var child in AtlasReader.Children(h, at))
        {
            if (RowText(h, child, depth + 1) is { } inner) { return inner; }
        }

        return null;
    }

    /// <summary>"3x Ad" -> 3 * fiyat; fiyati bilinmiyorsa null (Divine).</summary>
    private static double? RuneshapePrice(string text)
    {
        var count = 1;
        var name = text;
        if (RuneshapeCount.Match(text) is { Success: true } m)
        {
            count = int.Parse(m.Groups[1].Value);
            name = m.Groups[2].Value.Trim();
        }

        return LootPrices.Divine(name) is { } each ? each * count : null;
    }

    /// <summary>
    ///     Expedition tasinin soket sayisi (birlesimlerdeki en fazla run): StateMachine durum vektorunun ikinci degeri
    ///     (8 baytlik ogeler; ilk deger 1 = acilmamis, 7 = acildi, son deger 1 = acildi). Canli 16.12.2026: 4 runlu
    ///     birlesimler gosteren tas 4 diyor; ayni haritadaki diger taslar 3, 4, 5. Okunamazsa null.
    /// </summary>
    private static int? StoneSockets(IntPtr h, EntityReader.EntityInfo info)
    {
        if (!info.Components.TryGetValue("StateMachine", out var machine)) { return null; }

        var range = new byte[16];
        if (!EntityReader.Read(h, machine + StateMachineStates, range)) { return null; }

        var first = BitConverter.ToUInt64(range, 0);
        var last = BitConverter.ToUInt64(range, 8);
        if (!PlayerChain.LooksLikePointer(first) || last < first + 16 || last - first > 0x400) { return null; }

        var value = new byte[4];
        if (!EntityReader.Read(h, first + 8, value)) { return null; }
        var sockets = BitConverter.ToInt32(value, 0);
        return sockets is >= 1 and <= 20 ? sockets : null;
    }

    private static ulong? NearestStone(IntPtr h, (ulong Render, string Id, string Label)[] stones, PlayerPos player)
    {
        ulong? best = null;
        var bestDistance = 1500f * 1500f;
        var buffer = new byte[8];
        foreach (var stone in stones)
        {
            if (!EntityReader.Read(h, stone.Render + EntityReader.RenderPosition, buffer)) { continue; }
            var dx = BitConverter.ToSingle(buffer, 0) - player.X;
            var dy = BitConverter.ToSingle(buffer, 4) - player.Y;
            var distance = (dx * dx) + (dy * dy);
            if (distance < bestDistance) { best = stone.Render; bestDistance = distance; }
        }

        return best;
    }

    /// <summary>Sunulan birlesimlerin yanina fiyat; en degerlisi altin renkli cerceve ve "BEST". Cizdiyse true.</summary>
    private bool PaintRuneshape(PaintEventArgs e)
    {
        var rows = this.runeshapeRows;
        var h = this.handle;
        if (rows.Length == 0 || h == IntPtr.Zero) { return false; }

        var g = e.Graphics;
        var saved = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.None;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.SingleBitPerPixelGridFit;
        using var back = new SolidBrush(Color.FromArgb(20, 20, 20));
        using var gold = new SolidBrush(Color.FromArgb(255, 215, 0));
        using var white = new SolidBrush(Color.FromArgb(230, 230, 230));
        using var gray = new SolidBrush(Color.FromArgb(170, 170, 170));
        using var frame = new Pen(Color.FromArgb(255, 215, 0), 3f);

        foreach (var (row, text, best) in rows)
        {
            if (UiFinder.ElementRect(h, row, this.ClientSize.Width, this.ClientSize.Height) is not { } r) { continue; }

            var shown = best ? $"BEST  {text}" : text;
            var size = g.MeasureString(shown, RuneshapeFont);
            var x = r.X + r.Width + 8;
            var y = r.Y + ((r.Height - size.Height) / 2f);
            g.FillRectangle(back, x, y, size.Width, size.Height);
            g.DrawString(shown, RuneshapeFont, best ? gold : text == "?" ? gray : white, x, y);
            if (best) { g.DrawRectangle(frame, r.X - 2, r.Y - 2, r.Width + 4, r.Height + 4); }
        }

        g.SmoothingMode = saved;
        return true;
    }
}
