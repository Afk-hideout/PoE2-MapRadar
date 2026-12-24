using System.Drawing;

namespace Poe2Map;

/// <summary>
///     Bir hedefe (cikis kapisi) olan yurume mesafesinin butun izgaraya yayilmis hali.
///
///     Neden A* degil: oyuncu surekli yuruyor. A* her yeni konum icin bastan arama
///     ister (Radar oyle yapiyor, arka planda). Mesafe haritasi hedef basina BIR kez
///     hesaplaniyor; sonra oyuncu nerede olursa olsun yol, komsulardan mesafesi en
///     kucuk olana adim adim inerek her karede ucuza cikiyor.
///
///     Maliyet: duz adim 10, capraz 14, ve duvara yakinlik cezasi. Zemin degerleri
///     1-4 duvara yakin hucreler (5 = acik alan); ceza (5 - deger) * 3. Yol boylece
///     duvara surtunmeden koridorun ortasindan gidiyor.
///
///     Izgara 2x2 kaba hucrelere indiriliyor: 12420x828'lik bir alanda hedef basina
///     41 MB yerine 10 MB, ve hesap dort kat hizli. Kaba hucre, dort ince hucresinden
///     biri bile yurunebilirse yurunebilir - dar gecitler kapanmasin diye.
///
///     Algoritma Dial'in kova kuyrugu: maliyetler kucuk tamsayi oldugu icin ikili
///     yigindan cok daha hizli, milyonlarca hucrede dogrusal.
///
///     Mesafeler 64x64 hucrelik sayfalarda, yalnizca ulasilan yerlerde tutuluyor (24.12.2026).
///     Eskiden her hedef butun izgara kadar tek bir dizi aciyordu: Trial of the Sekhemas'in 3. katinda
///     (5313x11454, 20'den fazla cikis) hedef basina 61 MB, birkac yeniden hesaptan sonra toplam 7.5 GB.
/// </summary>
internal sealed class FlowField
{
    internal const int Factor = 2;

    private const int Unreached = int.MaxValue;
    private const int Buckets = 64;

    /// <summary>Hedefin cevresinde baslangic sayilan yurunebilir hucrelerin uzakligi (kaba hucre).</summary>
    private const int SeedRadius = 6;

    private const int PageBits = 6;
    private const int PageMask = (1 << PageBits) - 1;

    private static readonly (int Dx, int Dy, int Cost)[] Steps =
    {
        (1, 0, 10), (-1, 0, 10), (0, 1, 10), (0, -1, 10),
        (1, 1, 14), (1, -1, 14), (-1, 1, 14), (-1, -1, 14),
    };

    private readonly int width;
    private readonly int height;
    private readonly byte[] cost;
    private readonly int targetX;
    private readonly int targetY;
    private readonly int pagesPerRow;
    private readonly int[]?[] pages;

    private FlowField(byte[] cost, int width, int height, int targetX, int targetY)
    {
        this.cost = cost;
        this.width = width;
        this.height = height;
        this.targetX = targetX;
        this.targetY = targetY;
        this.pagesPerRow = (width + PageMask) >> PageBits;
        this.pages = new int[]?[this.pagesPerRow * ((height + PageMask) >> PageBits)];
    }

    /// <summary>Dunya konumunun kaba hucresi (tek eksen).</summary>
    private static int CoarseCell(float world) => (int)(world / PlayerChain.WorldPerCell) / Factor;

    private int DistanceAt(int x, int y)
    {
        var page = this.pages[((y >> PageBits) * this.pagesPerRow) + (x >> PageBits)];
        return page is null ? Unreached : page[((y & PageMask) << PageBits) | (x & PageMask)];
    }

    /// <summary>Hucrenin mesafesi, yazmak icin; sayfasi yoksa acilir.</summary>
    private ref int DistanceSlot(int x, int y)
    {
        ref var page = ref this.pages[((y >> PageBits) * this.pagesPerRow) + (x >> PageBits)];
        if (page is null)
        {
            page = GC.AllocateUninitializedArray<int>(1 << (2 * PageBits));
            Array.Fill(page, Unreached);
        }

        return ref page[((y & PageMask) << PageBits) | (x & PageMask)];
    }

    /// <summary>
    ///     Kaba maliyet izgarasi: 0 = kapali, 1..5 = en acik ince hucrenin degeri.
    ///     Kapilar sonra ekleniyor (OpenDoors).
    /// </summary>
    internal static byte[] BuildCostGrid(byte[] raw, int bytesPerRow, int gridX, int gridY, out int width, out int height)
    {
        width = (gridX + Factor - 1) / Factor;
        height = (gridY + Factor - 1) / Factor;
        var grid = new byte[(long)width * height];

        for (var y = 0; y < gridY; y++)
        {
            var row = (long)y * bytesPerRow;
            var cy = y / Factor;
            for (var x = 0; x < gridX; x++)
            {
                var index = row + (x / 2);
                if (index >= raw.Length) { break; }

                var v = (byte)((x & 1) == 0 ? raw[index] & 0x0F : raw[index] >> 4);
                if (v == 0) { continue; }
                if (v > 5) { v = 5; }

                var c = (cy * width) + (x / Factor);
                if (v > grid[c]) { grid[c] = v; }
            }
        }

        return grid;
    }

    /// <summary>
    ///     Kapilar (zeminde kapali gorunen ama acilan gecitler) yurunebilir sayiliyor: Radar'daki gibi kapinin
    ///     cevresindeki 5x5 ince hucre (kaba izgarada 3x3) acilir. Donen: bu cagrida acilan hucreler; kapilarin
    ///     hepsi zaten acildiysa bos. Gorulen kapi, uzaklasinca bellekten dusse de acik kalir.
    /// </summary>
    internal static List<int> OpenDoors(byte[] grid, int width, int height, IEnumerable<(float X, float Y)> doors)
    {
        var opened = new List<int>();
        foreach (var (dx, dy) in doors)
        {
            var cx = CoarseCell(dx);
            var cy = CoarseCell(dy);
            for (var oy = -1; oy <= 1; oy++)
            {
                for (var ox = -1; ox <= 1; ox++)
                {
                    var x = cx + ox;
                    var y = cy + oy;
                    if (x < 0 || y < 0 || x >= width || y >= height) { continue; }
                    var c = (y * width) + x;
                    if (grid[c] != 0) { continue; }
                    grid[c] = 3;
                    opened.Add(c);
                }
            }
        }

        return opened;
    }

    /// <summary>
    ///     Yeni acilan hucreler (OpenDoors) bu haritayi degistirir mi: ulasilan bir hucreye ya da hedefin
    ///     baslangic penceresine degiyorlarsa evet. Degmiyorlarsa harita oldugu gibi gecerli.
    /// </summary>
    internal bool AffectedBy(List<int> opened)
    {
        foreach (var c in opened)
        {
            var x = c % this.width;
            var y = c / this.width;
            if (Math.Abs(x - this.targetX) <= SeedRadius && Math.Abs(y - this.targetY) <= SeedRadius) { return true; }

            for (var ny = Math.Max(0, y - 1); ny <= Math.Min(this.height - 1, y + 1); ny++)
            {
                for (var nx = Math.Max(0, x - 1); nx <= Math.Min(this.width - 1, x + 1); nx++)
                {
                    if (this.DistanceAt(nx, ny) != Unreached) { return true; }
                }
            }
        }

        return false;
    }

    /// <summary>
    ///     Hedefe olan mesafeyi butun izgaraya yayar. Kapi cogu zaman duvarin icinde
    ///     durdugu icin hedefin cevresindeki yurunebilir hucreler de baslangic sayiliyor.
    /// </summary>
    internal static FlowField Build(byte[] cost, int width, int height, float targetX, float targetY)
    {
        var tx = CoarseCell(targetX);
        var ty = CoarseCell(targetY);
        var field = new FlowField(cost, width, height, tx, ty);

        var buckets = new List<int>[Buckets];
        for (var i = 0; i < Buckets; i++) { buckets[i] = new List<int>(); }
        var pending = 0;

        for (var y = Math.Max(0, ty - SeedRadius); y <= Math.Min(height - 1, ty + SeedRadius); y++)
        {
            for (var x = Math.Max(0, tx - SeedRadius); x <= Math.Min(width - 1, tx + SeedRadius); x++)
            {
                var c = (y * width) + x;
                if (cost[c] == 0) { continue; }
                field.DistanceSlot(x, y) = 0;
                buckets[0].Add(c);
                pending++;
            }
        }

        var current = 0;
        while (pending > 0)
        {
            var bucket = buckets[current & (Buckets - 1)];
            while (bucket.Count > 0)
            {
                var c = bucket[^1];
                bucket.RemoveAt(bucket.Count - 1);
                pending--;

                var x = c % width;
                var y = c / width;
                if (field.DistanceAt(x, y) != current) { continue; }

                foreach (var (sx, sy, stepCost) in Steps)
                {
                    var nx = x + sx;
                    var ny = y + sy;
                    if (nx < 0 || ny < 0 || nx >= width || ny >= height) { continue; }

                    var n = (ny * width) + nx;
                    if (cost[n] == 0) { continue; }

                    // Capraz adimda koseden kesme yok: iki yan komsu da acik olmali.
                    if (sx != 0 && sy != 0 &&
                        (cost[(y * width) + nx] == 0 || cost[(ny * width) + x] == 0))
                    {
                        continue;
                    }

                    var next = current + stepCost + ((5 - cost[n]) * 3);
                    ref var known = ref field.DistanceSlot(nx, ny);
                    if (next >= known) { continue; }

                    known = next;
                    buckets[next & (Buckets - 1)].Add(n);
                    pending++;
                }
            }

            current++;
        }

        return field;
    }

    /// <summary>
    ///     Oyuncunun dunya konumundan hedefe giden yol, INCE hucre koordinatlarinda.
    ///     Oyuncunun hucresine ulasilamiyorsa (kapi esigi, kopru) yakin cevrede
    ///     ulasilabilir en iyi hucreden basliyor. Yol yoksa bos liste.
    /// </summary>
    internal List<PointF> PathFrom(float worldX, float worldY, int maxSteps = 20000)
    {
        var path = new List<PointF>();
        var x = CoarseCell(worldX);
        var y = CoarseCell(worldY);
        if (x < 0 || y < 0 || x >= this.width || y >= this.height) { return path; }

        var distance = this.DistanceAt(x, y);
        if (distance == Unreached)
        {
            if (this.NearestReached(x, y, 10) is not { } near) { return path; }
            (x, y) = near;
            distance = this.DistanceAt(x, y);
        }

        for (var step = 0; step < maxSteps && distance > 0; step++)
        {
            if ((step & 1) == 0) { path.Add(new PointF((x * Factor) + (Factor / 2f), (y * Factor) + (Factor / 2f))); }

            var bestX = -1;
            var bestY = -1;
            var bestDistance = distance;
            foreach (var (sx, sy, _) in Steps)
            {
                var nx = x + sx;
                var ny = y + sy;
                if (nx < 0 || ny < 0 || nx >= this.width || ny >= this.height) { continue; }

                var d = this.DistanceAt(nx, ny);
                if (d >= bestDistance) { continue; }

                if (sx != 0 && sy != 0 &&
                    (this.cost[(y * this.width) + nx] == 0 || this.cost[(ny * this.width) + x] == 0))
                {
                    continue;
                }

                (bestX, bestY, bestDistance) = (nx, ny, d);
            }

            if (bestX < 0) { break; }
            (x, y, distance) = (bestX, bestY, bestDistance);
        }

        path.Add(new PointF((x * Factor) + (Factor / 2f), (y * Factor) + (Factor / 2f)));
        return path;
    }

    private (int X, int Y)? NearestReached(int cx, int cy, int radius)
    {
        (int X, int Y)? best = null;
        var bestDistance = Unreached;
        for (var y = Math.Max(0, cy - radius); y <= Math.Min(this.height - 1, cy + radius); y++)
        {
            for (var x = Math.Max(0, cx - radius); x <= Math.Min(this.width - 1, cx + radius); x++)
            {
                var d = this.DistanceAt(x, y);
                if (d >= bestDistance) { continue; }
                best = (x, y);
                bestDistance = d;
            }
        }

        return best;
    }
}
