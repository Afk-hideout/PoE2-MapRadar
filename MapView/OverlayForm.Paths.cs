using System.Drawing.Drawing2D;

namespace Poe2Map;

/// <summary>
///     Cikis yollari: oyuncudan alanin her cikis kapisina giden yol, her biri ayri renkte,
///     kapinin yaninda gittigi yerin adiyla.
///
///     Cikislar iki kaynaktan (TileExits): zemin karolari alan yuklenir yuklenmez butun
///     cikislari veriyor, uzaktakiler dahil; kapi varliklari yaklasinca yukleniyor ve
///     karo tahmininin yerine kesin konumu veriyor. Karolar alan basina bir kez okunuyor,
///     varliklar bes saniyede bir.
///
///     Her cikisa bir kez mesafe haritasi (FlowField) hesaplaniyor, konumu degisirse
///     (varlik yuklenip karo tahminini duzelttiginde) yeniden. Yeni bir kapi gorulunce
///     yalnizca o kapinin degdigi haritalar yeniden hesaplaniyor; Paths sekmesinde
///     kapatilan cikisa harita hic kurulmuyor.
///
///     Cizimde yol her karede mesafe haritasindan cikariliyor - oyuncu yuruyunce yeniden
///     arama yok. Kapiya varmis sayilacak kadar yakinsan o kapinin yolu cizilmiyor.
/// </summary>
internal sealed partial class OverlayForm
{
    private const int ExitRefreshMs = 5000;
    private const float PathWidth = 3f;
    private const float ReachedCells = 14f;

    /// <summary>
    ///     Cikis renkleri, bulunma sirasina gore. Canavar renkleriyle (kirmizi, mavi, sari,
    ///     kahverengi) karismayacak sekilde secildi.
    /// </summary>
    private static readonly Color[] ExitColors =
    {
        Color.FromArgb(0, 235, 235),     // camgobegi
        Color.FromArgb(235, 70, 235),    // eflatun
        Color.FromArgb(120, 255, 60),    // yesil
        Color.FromArgb(255, 150, 30),    // turuncu
        Color.FromArgb(245, 245, 245),   // beyaz
        Color.FromArgb(255, 130, 190),   // pembe
    };

    private static readonly Font ExitLabelFont = new("Segoe UI", 9f, FontStyle.Bold);
    private static readonly SolidBrush LabelShadow = new(Color.FromArgb(20, 20, 20));

    private sealed class PathTarget
    {
        internal required TileExits.Target Exit;

        /// <summary>Yolu cizilmeyecek (Paths sekmesinde kapatilmis) cikista null.</summary>
        internal required FlowField? Field;
        internal required Pen Pen;
        internal required SolidBrush Brush;
        internal int LastCell = -1;
        internal long LastPathTick;
        internal PointF[] LastPoints = Array.Empty<PointF>();
    }

    /// <summary>Kosarken her kaba hucrede yolu bastan yurumek yerine en sik bu arayla (ms); fark oyuncu isaretinin altinda kaliyor.</summary>
    private const long PathRefreshMs = 60;

    /// <summary>Rota pencerenin ne kadar disina cizilsin: kaydirilan goruntunun kenar payi kadar ki kayarken kenarda bosluk olmasin.</summary>
    private int RouteEdge => this.composer is null ? 12 : SlideMargin;

    /// <summary>Cizilen cizginin asil yoldan ayrilabilecegi en cok mesafe, hucre (~yarim piksel).</summary>
    private const float RouteTolerance = 0.6f;

    private readonly Dictionary<(uint, ulong), EntityReader.EntityInfo?> exitCache = new();
    private readonly Dictionary<string, Color> exitColors = new(StringComparer.Ordinal);
    private System.Threading.Timer? pathTimer;
    private PathTarget[] pathTargets = Array.Empty<PathTarget>();
    private List<TileExits.Target>? tileTargets;
    private int tileListGeneration;
    private int tileAreaGeneration;
    private ulong pathArea;
    private byte[]? costGrid;
    private byte[]? costRaw;
    private int costWidth;
    private int costHeight;

    /// <summary>Maliyet izgarasi yenilenince ya da bir kapi acilinca artar; izlenen esyalarin yollari buna bakiyor.</summary>
    private int costVersion;

    private int pathRefreshing;

    /// <summary>SetArea'dan cagriliyor; zamanlayiciyi bir kez kurar.</summary>
    private void StartPathTracking()
    {
        if (this.pathTimer is not null) { return; }

        this.pathTimer = new System.Threading.Timer(_ => this.RefreshExits(), null, 500, ExitRefreshMs);
        this.Disposed += (_, _) => this.pathTimer?.Dispose();
    }

    private void RefreshExits()
    {
        if (Interlocked.Exchange(ref this.pathRefreshing, 1) == 1) { return; }

        try
        {
            var h = this.handle;
            var area = this.areaBase;
            var raw = this.raw;
            var bytesPerRow = this.rawBytesPerRow;
            var gridX = this.gridWidth;
            var gridY = this.gridHeight;

            if (h == IntPtr.Zero || area == 0 || raw is null || gridX <= 0 || gridY <= 0)
            {
                this.pathTargets = Array.Empty<PathTarget>();
                return;
            }

            if (area != this.pathArea)
            {
                this.exitCache.Clear();
                this.exitColors.Clear();
                this.pathTargets = Array.Empty<PathTarget>();
                this.tileTargets = null;
                this.costGrid = null;
                this.pathArea = area;
            }

            // Cikis listesi yeni indirildiyse (ExitListFeed) ya da oyunun gunlugu yeni bir alan kimligi
            // yazdiysa (GameLog) bu alanin karolari yeniden eslensin. Kimlik satiri alan yuklenirken
            // yaziliyor; alan ondan once gorulduyse bir sonraki turda dogru kimlikle yeniden eslenir.
            GameLog.Poll(h);
            if (this.tileListGeneration != TileExits.ListGeneration || this.tileAreaGeneration != GameLog.Generation)
            {
                this.tileTargets = null;
                this.tileListGeneration = TileExits.ListGeneration;
                this.tileAreaGeneration = GameLog.Generation;
            }

            // Karolar statik: alan basina bir kez.
            this.tileTargets ??= TileExits.FromTiles(
                TileReader.Read(h, area + AreaLayout.Terrain, gridX / TileReader.CellsPerTile, gridY / TileReader.CellsPerTile),
                GameLog.AreaId);

            var doors = new List<(float X, float Y)>();
            var entities = ExitFinder.Find(h, area, this.exitCache, doors);
            var candidates = TileExits.WithEntities(this.tileTargets, entities);
            var exits = TileExits.Drawable(candidates);
            this.LogExits(candidates, exits.Count);
            this.seenExitNames = exits.Select(x => x.Name).Distinct().ToArray();

            var previous = this.pathTargets;
            var grid = this.costGrid;
            var fresh = grid is null || !ReferenceEquals(this.costRaw, raw);
            if (fresh)
            {
                grid = FlowField.BuildCostGrid(raw, bytesPerRow, gridX, gridY, out this.costWidth, out this.costHeight);
                previous = Array.Empty<PathTarget>();
            }

            // Izgara yerinde degisiyor: acik kalan haritalar da ayni diziyi okuyor, eski kopyalar bellekte birikmiyor.
            var opened = FlowField.OpenDoors(grid!, this.costWidth, this.costHeight, doors);
            this.costGrid = grid;
            this.costRaw = raw;
            if (fresh || opened.Count > 0) { Interlocked.Increment(ref this.costVersion); }

            var hidden = this.hiddenPaths;
            var next = new List<PathTarget>(exits.Count);

            foreach (var exit in exits)
            {
                // Renk anahtara bagli: yeni bir cikis eklenince eskilerin rengi degismesin.
                if (!this.exitColors.TryGetValue(exit.Key, out var color))
                {
                    color = ExitColors[this.exitColors.Count % ExitColors.Length];
                    this.exitColors[exit.Key] = color;
                }

                var wanted = !hidden.Contains(exit.Name);
                var old = previous.FirstOrDefault(t => t.Exit == exit);
                if (old is not null && (wanted ? old.Field is { } field && !field.AffectedBy(opened) : old.Field is null))
                {
                    next.Add(old);
                    continue;
                }

                next.Add(new PathTarget
                {
                    Exit = exit,
                    Field = wanted ? FlowField.Build(grid!, this.costWidth, this.costHeight, exit.X, exit.Y) : null,
                    Pen = new Pen(color, PathWidth) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round },
                    Brush = new SolidBrush(color),
                });
            }

            // Hesap surerken alan degistiyse sonucu yazma.
            if (area == this.areaBase) { this.pathTargets = next.ToArray(); }
        }
        catch (Exception ex)
        {
            // Acilan kapilar izgaraya islenmis ama haritalar yenilenmemis olabilir: bir sonraki tur bastan kursun.
            this.costGrid = null;
            CrashLog.Write("cikis yollari", ex);
        }
        finally
        {
            Interlocked.Exchange(ref this.pathRefreshing, 0);
        }
    }

    private HashSet<string> hiddenPaths = new(StringComparer.OrdinalIgnoreCase);
    private volatile string[] seenExitNames = Array.Empty<string>();

    /// <summary>Bu alanda cizilebilir cikislarin adlari.</summary>
    internal string[] SeenExitNames => this.seenExitNames;

    /// <summary>Adi bu kumede olan cikis hic cizilmiyor (yol, isaret, ad).</summary>
    internal void SetHiddenPaths(IEnumerable<string> names)
    {
        this.hiddenPaths = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);

        // Yeni acilan cikisin haritasi simdi kurulsun, bir sonraki turu beklemesin.
        this.pathTimer?.Change(0, ExitRefreshMs);
        this.Invalidate();
    }

    private string lastExitLog = "";

    /// <summary>
    ///     Cikis listesi degisince tek satir: kac cikis cizilir, kac tahmin elendi, adlari ve oyuncuya
    ///     uzakliklari, ve Radar listesinin yuklenip yuklenmedigi (liste 0 = yok). "Su cikisa neden yol
    ///     cizilmiyor" sorusu ekran goruntusu olmadan buradan cevaplaniyor.
    /// </summary>
    private void LogExits(List<TileExits.Target> candidates, int drawn)
    {
        var key = string.Join("|", candidates.Select(t => $"{t.Name}@{t.X:F0},{t.Y:F0}{(t.Generic ? "!" : "")}"));
        if (key == this.lastExitLog) { return; }
        this.lastExitLog = key;

        var player = this.Player;
        string Far(TileExits.Target t) => player is { } p
            ? $" {Math.Sqrt(((t.X - p.X) * (t.X - p.X)) + ((t.Y - p.Y) * (t.Y - p.Y))):F0}"
            : "";

        CrashLog.Write($"cikislar: {drawn} cizilir, {candidates.Count - drawn} elendi, liste {TileExits.RadarListCount}, alan {GameLog.AreaId ?? "?"}  " +
                       string.Join("; ", candidates.Select(t => $"{(t.Generic ? "ELENDI " : "")}{t.Name}{Far(t)}")), null);
    }

    /// <summary>Oyuncudan her cikisa yol, cikisin yerine bir isaret ve ad. PaintOverlay'den cagriliyor.</summary>
    private void PaintPaths(PaintEventArgs e, Matrix transform, PlayerPos player)
    {
        var targets = this.pathTargets;
        if (targets.Length == 0) { return; }

        var saved = e.Graphics.SmoothingMode;
        e.Graphics.SmoothingMode = SmoothingMode.None;

        var playerCell = ((int)(player.Y / PlayerPos.UnitsPerCell) / FlowField.Factor * 100000) +
                         ((int)(player.X / PlayerPos.UnitsPerCell) / FlowField.Factor);

        foreach (var target in targets)
        {
            if (this.hiddenPaths.Contains(target.Exit.Name)) { continue; }

            var ex = (target.Exit.X - player.X) / PlayerPos.UnitsPerCell;
            var ey = (target.Exit.Y - player.Y) / PlayerPos.UnitsPerCell;
            var reached = (ex * ex) + (ey * ey) < ReachedCells * ReachedCells;

            if (!reached && target.Field is { } field)
            {
                // Oyuncu kaba hucre degistirmediyse yol ayni; mesafe haritasini yeniden yurume.
                var now = Environment.TickCount64;
                if (target.LastCell != playerCell && now - target.LastPathTick >= PathRefreshMs)
                {
                    target.LastPathTick = now;
                    var path = field.PathFrom(player.X, player.Y);

                    // Mesafe haritasi kapinin cevresini hedef sayiyor (kapi cogu zaman duvarin
                    // icinde); yol bu yuzden kapidan ~18 hucre once bitiyordu. Son parcayi
                    // kapinin kendisine duz cizgiyle bagliyoruz.
                    if (path.Count > 0)
                    {
                        path.Add(new PointF(target.Exit.X / PlayerPos.UnitsPerCell, target.Exit.Y / PlayerPos.UnitsPerCell));
                    }

                    target.LastPoints = RouteLine.Simplify(
                        path.ConvertAll(q => new PointF(q.X + this.MapOffsetX, q.Y + this.MapOffsetY)), RouteTolerance);
                    target.LastCell = playerCell;
                }

                RouteLine.Draw(e.Graphics, target.Pen, target.LastPoints, transform, this.ClientSize, this.RouteEdge);
            }

            // Cikisin yeri: kucuk dolu kare ve gittigi yer. Yol cizilmese de gorunsun.
            var marker = new[]
            {
                new PointF((target.Exit.X / PlayerPos.UnitsPerCell) + this.MapOffsetX,
                           (target.Exit.Y / PlayerPos.UnitsPerCell) + this.MapOffsetY),
            };
            transform.TransformPoints(marker);
            var m = marker[0];

            e.Graphics.FillRectangle(target.Brush, m.X - 6, m.Y - 6, 12, 12);
            e.Graphics.DrawRectangle(MonsterOutline, m.X - 6, m.Y - 6, 12, 12);

            // Saydamlik anahtari saf siyah; golge 20'lik gri, yazi okunakli kalsin. Kenar
            // yumusatmasi siyaha karisip bulanik hale getirdigi icin tek bit yazi.
            e.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.SingleBitPerPixelGridFit;
            e.Graphics.DrawString(target.Exit.Name, ExitLabelFont, LabelShadow, m.X + 10, m.Y - 7);
            e.Graphics.DrawString(target.Exit.Name, ExitLabelFont, target.Brush, m.X + 9, m.Y - 8);
        }

        e.Graphics.SmoothingMode = saved;
    }
}
