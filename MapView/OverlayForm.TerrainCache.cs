using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace Poe2Map;

/// <summary>
///     Zemin onbellegi (12.12.2026).
///
///     Eskiden her karede butun zemin bitmap'i (buyuk alanlarda 12351x2553 hucre, 126 MB) dondurme
///     ve olcek matrisiyle GDI+ uzerinden ciziliyordu: arayuz is parcacigi bir cekirdegi tamamen
///     dolduruyordu ve overlay saniyede ancak ~30 kare cizebiliyordu.
///
///     Simdi zemin, pencereden her yonde dortte bir buyuk bir DIB'e kendi kodumuzla bir kez
///     ciziliyor (en yakin komsu, ayni goruntu) ve her karede o DIB'ten pencere boyunda bir parca
///     BitBlt ile kopyalaniyor; kaydirma tam piksele yuvarlaniyor. Yeniden cizim yalnizca harita,
///     olcek (zoom), pencere boyu degisince ya da kaydirma kenar payindan tasinca. Tam piksel
///     kaydirma ayrica yururken ince cizgilerin kare kare kaynamasini da bitiriyor.
///
///     Hucre basina bir bayt boya numarasi tutuluyor (eski 32 bitlik bitmap'in dortte biri).
/// </summary>
internal sealed partial class OverlayForm
{
    /// <summary>Hucre basina boya numarasi (0 = bos) ve boyalarin siyah zemin uzerindeki rengi (0x00RRGGBB).</summary>
    private sealed record TerrainImage(byte[] Index, int Width, int Height, int[] Palette);

    private TerrainImage? terrain;

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public int Size;
        public int Width;
        public int Height;
        public short Planes;
        public short BitCount;
        public int Compression;
        public int SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public int ClrUsed;
        public int ClrImportant;
    }

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BitmapInfoHeader info, uint usage, out IntPtr bits,
        IntPtr section, uint offset);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr obj);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern bool BitBlt(IntPtr dest, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);

    [DllImport("gdi32.dll")]
    private static extern bool GdiFlush();

    private const uint SrcCopy = 0x00CC0020;

    private IntPtr cacheDc;
    private IntPtr cacheDib;
    private IntPtr cacheOld;
    private IntPtr cacheBits;
    private int cacheW;
    private int cacheH;
    private int cacheMarginX;
    private int cacheMarginY;
    private TerrainImage? cacheFor;
    private Size cacheClient;
    private float cacheA;
    private float cacheB;
    private float cacheC;
    private float cacheD;
    private float cacheTx;
    private float cacheTy;

    /// <summary>
    ///     Zemini onbellekten g'ye kopyalar; butun pencereyi kaplar (bos yerler siyah = saydam).
    ///     Zeminin gercekte cizildigi donusumu doner: m'nin otelemesi tam piksele yuvarlanmis hali.
    ///     Yollar, canavarlar ve isaret bununla cizilmeli ki zeminle ayni yere otursun.
    /// </summary>
    private Matrix DrawTerrain(Graphics g, Matrix m)
    {
        var img = this.terrain;
        var client = this.ClientSize;
        if (img is null || client.Width <= 0 || client.Height <= 0)
        {
            g.Clear(Color.Black);
            return m;
        }

        // Hucre -> ekran: (x*a + y*c + tx, x*b + y*d + ty)
        var e = m.Elements;
        float a = e[0], b = e[1], c = e[2], d = e[3], tx = e[4], ty = e[5];

        var rebuild = !ReferenceEquals(img, this.cacheFor) || client != this.cacheClient ||
                      a != this.cacheA || b != this.cacheB || c != this.cacheC || d != this.cacheD;

        int sx = 0, sy = 0;
        if (!rebuild)
        {
            sx = (int)MathF.Round(this.cacheTx + this.cacheMarginX - tx);
            sy = (int)MathF.Round(this.cacheTy + this.cacheMarginY - ty);
            rebuild = sx < 0 || sy < 0 || sx > 2 * this.cacheMarginX || sy > 2 * this.cacheMarginY;
        }

        if (rebuild)
        {
            var t = PaintProfile.Now;
            var built = this.BuildTerrainCache(img, client, a, b, c, d, tx, ty);
            this.Profile.Add(PaintProfile.CacheBuild, t);
            if (!built)
            {
                g.Clear(Color.Black);
                return m;
            }

            sx = this.cacheMarginX;
            sy = this.cacheMarginY;
        }

        var hdc = g.GetHdc();
        try { BitBlt(hdc, 0, 0, client.Width, client.Height, this.cacheDc, sx, sy, SrcCopy); }
        finally { g.ReleaseHdc(hdc); }

        return new Matrix(a, b, c, d, this.cacheTx + this.cacheMarginX - sx, this.cacheTy + this.cacheMarginY - sy);
    }

    private bool BuildTerrainCache(TerrainImage img, Size client, float a, float b, float c, float d, float tx, float ty)
    {
        var det = ((double)a * d) - ((double)c * b);
        if (Math.Abs(det) < 1e-9) { return false; }

        var mx = Math.Max(64, client.Width / 4);
        var my = Math.Max(64, client.Height / 4);
        var w = client.Width + (2 * mx);
        var h = client.Height + (2 * my);

        if (this.cacheDc == IntPtr.Zero || w != this.cacheW || h != this.cacheH)
        {
            this.FreeTerrainCache();

            var info = new BitmapInfoHeader
            {
                Size = Marshal.SizeOf<BitmapInfoHeader>(),
                Width = w,
                Height = -h, // yukaridan asagi: satir v, bellekte v. satir
                Planes = 1,
                BitCount = 32,
            };

            var dib = CreateDIBSection(IntPtr.Zero, ref info, 0, out var bits, IntPtr.Zero, 0);
            if (dib == IntPtr.Zero || bits == IntPtr.Zero) { return false; }

            var dc = CreateCompatibleDC(IntPtr.Zero);
            if (dc == IntPtr.Zero)
            {
                DeleteObject(dib);
                return false;
            }

            this.cacheOld = SelectObject(dc, dib);
            this.cacheDc = dc;
            this.cacheDib = dib;
            this.cacheBits = bits;
            this.cacheW = w;
            this.cacheH = h;
        }

        this.cacheMarginX = mx;
        this.cacheMarginY = my;
        this.cacheFor = img;
        this.cacheClient = client;
        this.cacheA = a;
        this.cacheB = b;
        this.cacheC = c;
        this.cacheD = d;
        this.cacheTx = tx;
        this.cacheTy = ty;

        // Ekran -> hucre: [a c; b d] matrisinin tersi. Onbellek pikseli (u, v)'nin merkezi ekranda
        // (u + 0.5 - mx, v + 0.5 - my) noktasi; satir boyunca u bir artinca hucre (ia, ib) kadar ilerliyor.
        var ia = d / det;
        var ic = -c / det;
        var ib = -b / det;
        var id = a / det;
        var ox = (double)tx + mx;
        var oy = (double)ty + my;

        var index = img.Index;
        var palette = img.Palette;
        var gw = img.Width;
        var gh = img.Height;
        var bitsAt = this.cacheBits;

        // Baska bir GDI cagrisi DIB'e yazmis olabilir; dogrudan bellege yazmadan once bosalt.
        GdiFlush();

        Parallel.For(0, h, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 8) },
            () => new int[w],
            (v, _, row) =>
            {
                var py = v + 0.5 - oy;
                var px = 0.5 - ox;
                var x = (ia * px) + (ic * py);
                var y = (ib * px) + (id * py);

                for (var u = 0; u < w; u++)
                {
                    row[u] = x >= 0 && y >= 0 && x < gw && y < gh ? palette[index[((int)y * gw) + (int)x]] : 0;
                    x += ia;
                    y += ib;
                }

                Marshal.Copy(row, 0, bitsAt + (v * w * 4), w);
                return row;
            },
            _ => { });

        return true;
    }

    private void FreeTerrainCache()
    {
        if (this.cacheDc != IntPtr.Zero)
        {
            SelectObject(this.cacheDc, this.cacheOld);
            DeleteDC(this.cacheDc);
        }

        if (this.cacheDib != IntPtr.Zero) { DeleteObject(this.cacheDib); }

        this.cacheDc = IntPtr.Zero;
        this.cacheDib = IntPtr.Zero;
        this.cacheOld = IntPtr.Zero;
        this.cacheBits = IntPtr.Zero;
        this.cacheW = 0;
        this.cacheH = 0;
        this.cacheFor = null;
    }

    /// <summary>Rengin, verilen saydamlikla siyahin uzerine konmus hali (GDI+ karisimiyla ayni).</summary>
    private static int OverBlack(Color color, int alpha) =>
        (((color.R * alpha) + 127) / 255 << 16) | (((color.G * alpha) + 127) / 255 << 8) | (((color.B * alpha) + 127) / 255);
}
