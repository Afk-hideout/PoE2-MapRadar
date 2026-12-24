using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Poe2Map;

/// <summary>
///     Overlay karesinin cizildigi kendi goruntumuz (24.12.2026): pencere boyunda, saydam zeminli, onceden alfayla
///     carpilmis BGRA. Iki tane: biri cizilen kare, digeri ekrandaki son kare. Ikisi karsilastirilip yalnizca gercekten
///     degisen dikdortgenler ekrana gonderiliyor; hicbir sey degismediyse ekrana hic dokunulmuyor.
///
///     Her satirin dolu araligi tutuluyor: temizlerken yalnizca eski dolu yer siliniyor, bos satirlar hic karsilastirilmiyor.
/// </summary>
internal sealed unsafe class FrameCanvas : IDisposable
{
    private sealed class Page
    {
        internal byte* Bits;
        internal Bitmap Image = null!;
        internal int[] From = [];
        internal int[] To = [];
    }

    private const int BandHeight = 32;

    /// <summary>
    ///     Iki dikdortgeni birlestirmek en cok bu kadar fazladan piksel yuklemeye deger. Olculen (24.12.2026, 80 kare/sn):
    ///     her ayri yukleme ekran kartinda ~0.1 megapiksel yuklemek kadar tutuyor.
    /// </summary>
    private const int MergeSlack = 100_000;

    private readonly Page[] pages = [new Page(), new Page()];
    private readonly List<Rectangle> changed = new();
    private int drawing;
    private bool all = true;

    internal Size Size { get; }
    internal int Stride { get; }

    /// <summary>Son biten kare (End'den sonra): sol ust pikselin adresi.</summary>
    internal IntPtr Bits { get; private set; }

    /// <summary>Son karede ekrana gonderilen piksel sayisi (gunluk icin).</summary>
    internal long ChangedPixels { get; private set; }

    internal FrameCanvas(Size size)
    {
        this.Size = size;
        this.Stride = size.Width * 4;
        var bytes = (nuint)this.Stride * (nuint)size.Height;
        foreach (var p in this.pages)
        {
            p.Bits = (byte*)NativeMemory.AlignedAlloc(bytes, 64);
            NativeMemory.Clear(p.Bits, bytes);
            p.Image = new Bitmap(size.Width, size.Height, this.Stride, PixelFormat.Format32bppPArgb, (IntPtr)p.Bits);
            p.From = new int[size.Height];
            p.To = new int[size.Height];
        }
    }

    /// <summary>Ekrandaki goruntu kayboldu (aygit yeniden kuruldu): siradaki kare tamamen gonderilsin.</summary>
    internal void Forget() => this.all = true;

    /// <summary>Yeni kareye baslar: bos (saydam) goruntuye cizen Graphics. Bitince Dispose edilip End cagrilmali.</summary>
    internal Graphics Begin()
    {
        var p = this.pages[this.drawing];
        for (var y = 0; y < this.Size.Height; y++)
        {
            var from = p.From[y];
            var to = p.To[y];
            if (to > from) { new Span<uint>(p.Bits + ((long)y * this.Stride) + (from * 4), to - from).Clear(); }
        }

        return Graphics.FromImage(p.Image);
    }

    /// <summary>Kareyi bitirir; onceki kareden farkli dikdortgenler (bos liste = ayni kare).</summary>
    internal List<Rectangle> End()
    {
        var now = this.pages[this.drawing];
        var old = this.pages[1 - this.drawing];
        var width = this.Size.Width;
        var height = this.Size.Height;
        this.changed.Clear();

        for (var top = 0; top < height; top += BandHeight)
        {
            int left = int.MaxValue, right = 0, first = -1, last = 0;
            for (var y = top; y < Math.Min(height, top + BandHeight); y++)
            {
                var row = new ReadOnlySpan<uint>(now.Bits + ((long)y * this.Stride), width);
                var a = row.IndexOfAnyExcept(0u);
                var b = a < 0 ? 0 : row.LastIndexOfAnyExcept(0u) + 1;
                if (a < 0) { a = 0; }
                now.From[y] = a;
                now.To[y] = b;

                int oa = old.From[y], ob = old.To[y];
                if (a == b && oa == ob) { continue; }

                var from = a == b ? oa : oa == ob ? a : Math.Min(a, oa);
                var to = Math.Max(b, ob);
                var n = row[from..to];
                var o = new ReadOnlySpan<uint>(old.Bits + ((long)y * this.Stride) + (from * 4), to - from);
                var same = n.CommonPrefixLength(o);
                if (same == n.Length) { continue; }

                // sagdan da ayni olan kisim atlaniyor (64 piksellik adimlarla)
                while (n.Length - same > 64 && n[^64..].SequenceEqual(o[^64..]))
                {
                    n = n[..^64];
                    o = o[..^64];
                }

                left = Math.Min(left, from + same);
                right = Math.Max(right, from + n.Length);
                if (first < 0) { first = y; }
                last = y;
            }

            if (first >= 0) { this.Add(Rectangle.FromLTRB(left, first, right, last + 1)); }
        }

        if (this.all)
        {
            this.all = false;
            this.changed.Clear();
            this.changed.Add(new Rectangle(Point.Empty, this.Size));
        }

        this.ChangedPixels = this.changed.Sum(r => (long)r.Width * r.Height);
        this.Bits = (IntPtr)now.Bits;
        this.drawing = 1 - this.drawing;
        return this.changed;
    }

    /// <summary>
    ///     Son karenin opak ve cevresi de ayni renk olan birkac pikseli, ayri satirlardan: "cizdigimiz sey gercekten
    ///     ekranda mi" sinavi icin (OverlayForm.ScreenCheck.cs).
    /// </summary>
    internal List<(Point At, uint Color)> Samples(int count)
    {
        var found = new List<(Point, uint)>();
        var p = this.pages[1 - this.drawing];
        var bits = (uint*)p.Bits;
        var width = this.Size.Width;
        for (var y = 2; y < this.Size.Height - 2 && found.Count < count; y += 7)
        {
            var row = bits + ((long)y * width);
            for (var x = Math.Max(2, p.From[y]); x < Math.Min(width - 2, p.To[y]); x++)
            {
                var c = row[x];
                if (c >> 24 != 255 || row[x - 1] != c || row[x + 1] != c || row[x - width] != c || row[x + width] != c) { continue; }
                found.Add((new Point(x, y), c & 0xFFFFFF));
                break;
            }
        }

        return found;
    }

    /// <summary>Bir ustteki dikdortgenle birlestirmek ucuzsa birlestirir, degilse yeni dikdortgen.</summary>
    private void Add(Rectangle r)
    {
        if (this.changed.Count > 0)
        {
            var previous = this.changed[^1];
            var union = Rectangle.Union(previous, r);
            if (Area(union) <= Area(previous) + Area(r) + MergeSlack)
            {
                this.changed[^1] = union;
                return;
            }
        }

        this.changed.Add(r);
    }

    private static long Area(Rectangle r) => (long)r.Width * r.Height;

    public void Dispose()
    {
        foreach (var p in this.pages)
        {
            p.Image?.Dispose();
            if (p.Bits != null) { NativeMemory.AlignedFree(p.Bits); }
            p.Bits = null;
        }
    }
}
