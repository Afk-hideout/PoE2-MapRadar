using System.Runtime.InteropServices;

namespace Poe2Map;

/// <summary>
///     Overlay'i ekrana basmanin ucuz yolu (24.12.2026): DirectComposition, uc katman.
///
///     En altta ZEMIN: karolarin kabi (OverlayForm.TerrainTiles.cs); her karo ekran kartina bir kez yukleniyor, harita
///     kayarken sadece kabin yeri degisiyor. Ustunde ICERIK: yollar, canavarlar, yazilar; yalnizca degisen dikdortgen
///     yukleniyor. En ustte OYUNCU ISARETI. Hepsinin degisikligi tek Commit ile birlikte ekrana cikiyor, birbirinden
///     kaymaz. Yukleme ekran kartinda oyunun isini boluyor, yer degistirmek bolmuyor: kayma OverlayForm.Slide.cs'de.
///
///     Eski yolda (siyah saydamlik anahtarli pencere) her kare 1920x1080'in tamami DWM'ye kopyalaniyordu; olculen
///     (RTX 3080, 239 Hz): ekran saniyede 230 yerine 138-150 kez birlestiriliyordu, bu yolda 214.
///     COM cagrilari dogrudan vtable'dan, ek paket yok. Bir adim basarisizsa cagiran eski yola gecer
///     (OverlayForm.Composition.cs). Yalnizca arayuz is parcacigindan kullanilir.
/// </summary>
internal sealed unsafe class CompositionPresenter : IDisposable
{
    [DllImport("d3d11.dll")]
    private static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, uint flags, IntPtr levels, uint levelCount,
        uint sdkVersion, out IntPtr device, out int level, out IntPtr context);

    [DllImport("dcomp.dll")]
    private static extern int DCompositionCreateDevice(IntPtr dxgiDevice, in Guid iid, out IntPtr device);

    [StructLayout(LayoutKind.Sequential)]
    private struct Box { public uint Left, Top, Front, Right, Bottom, Back; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    private static readonly Guid DxgiDeviceId = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
    private static readonly Guid TextureId = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
    private static readonly Guid CompositionId = new("C37EA93A-E7AA-450D-B16F-9746CB0407F3");

    /// <summary>Ekran kartindaki bir goruntu ve ekrandaki yeri.</summary>
    internal sealed class Layer
    {
        internal IntPtr Visual;
        internal IntPtr Surface;
        internal Size Size;
        internal Point At = new(int.MinValue, 0);
        internal bool Shown;
        internal bool Attached = true;
    }

    private IntPtr device, context, composition, target, root, effect;
    internal readonly Layer Terrain = new();
    internal readonly Layer Moving = new();
    internal readonly Layer Mark = new();

    /// <summary>Ekran karti aygitini kurar; pencereye baglamak icin Attach. Olmazsa null ve sebebi.</summary>
    internal static CompositionPresenter? TryCreate(out string why)
    {
        var p = new CompositionPresenter();
        try { why = p.Create(); }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { why = ex.Message; }
        if (why.Length == 0) { return p; }
        p.Dispose();
        return null;
    }

    private static void** Vt(IntPtr o) => *(void***)o;

    private string Create()
    {
        // BGRA (GDI goruntu duzeni) + tek is parcacigi + surucunun ek is parcaciklari yok
        var hr = D3D11CreateDevice(IntPtr.Zero, 1, IntPtr.Zero, 0x20 | 0x1 | 0x8, IntPtr.Zero, 0, 7, out this.device, out _, out this.context);
        if (hr < 0) { return $"D3D11CreateDevice {hr:X8}"; }
        IntPtr dxgi, v, e;
        fixed (Guid* id = &DxgiDeviceId) { hr = ((delegate* unmanaged<IntPtr, Guid*, IntPtr*, int>)Vt(this.device)[0])(this.device, id, &dxgi); }
        if (hr < 0) { return $"IDXGIDevice {hr:X8}"; }
        hr = DCompositionCreateDevice(dxgi, CompositionId, out this.composition);
        Marshal.Release(dxgi);
        if (hr < 0) { return $"DCompositionCreateDevice {hr:X8}"; }
        if ((hr = ((delegate* unmanaged<IntPtr, IntPtr*, int>)Vt(this.composition)[7])(this.composition, &v)) < 0) { return $"CreateVisual {hr:X8}"; }
        this.root = v;
        if ((hr = ((delegate* unmanaged<IntPtr, IntPtr*, int>)Vt(this.composition)[23])(this.composition, &e)) < 0) { return $"CreateEffectGroup {hr:X8}"; }
        this.effect = e;
        foreach (var layer in new[] { this.Terrain, this.Moving, this.Mark })
        {
            if (!this.AddLayer(this.root, layer)) { return "CreateVisual"; }
        }

        return "";
    }

    private readonly List<Layer> extra = new();

    /// <summary>parent katmaninin icinde yeni bir katman (yeri ona gore); olmazsa null.</summary>
    internal Layer? NewLayer(Layer parent)
    {
        var layer = new Layer();
        if (!this.AddLayer(parent.Visual, layer)) { return null; }
        this.extra.Add(layer);
        return layer;
    }

    private bool AddLayer(IntPtr parent, Layer layer)
    {
        IntPtr v;
        if (((delegate* unmanaged<IntPtr, IntPtr*, int>)Vt(this.composition)[7])(this.composition, &v) < 0) { return false; }
        layer.Visual = v;
        // insertAbove = 0 ve komsu yok: "hicbir kardesin altinda degil", yani en uste
        return ((delegate* unmanaged<IntPtr, IntPtr, int, IntPtr, int>)Vt(parent)[16])(parent, v, 0, IntPtr.Zero) >= 0;
    }

    /// <summary>Goruntuyu pencereye baglar (pencere yeniden yaratilirsa yeniden cagrilir). Bos = tamam, yoksa sebebi.</summary>
    internal string Attach(IntPtr window)
    {
        if (this.target != IntPtr.Zero) { Marshal.Release(this.target); this.target = IntPtr.Zero; }
        IntPtr t;
        int hr;
        if ((hr = ((delegate* unmanaged<IntPtr, IntPtr, int, IntPtr*, int>)Vt(this.composition)[6])(this.composition, window, 1, &t)) < 0) { return $"CreateTargetForHwnd {hr:X8}"; }
        this.target = t;
        if ((hr = ((delegate* unmanaged<IntPtr, IntPtr, int>)Vt(this.target)[3])(this.target, this.root)) < 0) { return $"SetRoot {hr:X8}"; }
        return this.Commit() ? "" : "Commit";
    }

    /// <summary>En uzun suren yukleme ve Commit, ms ve yuklenen megapiksel (gunluk icin; okununca sifirlaniyor).</summary>
    internal string TakeSlowest()
    {
        var text = $"en uzun yukleme {this.slowUpload:0.0} ms ({this.slowPixels / 1e6:0.0} MP: {this.slowParts}), commit {this.slowCommit:0.0} ms";
        this.slowUpload = this.slowCommit = 0;
        return text;
    }

    private double slowUpload;
    private double slowCommit;
    private long slowPixels;
    private string slowParts = "";

    private static double Since(long start) => System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;

    /// <summary>Biriken butun degisiklikleri tek seferde ekrana verir. false: aygit kayip, yeniden kurulmali.</summary>
    internal bool Commit()
    {
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        var hr = ((delegate* unmanaged<IntPtr, int>)Vt(this.composition)[3])(this.composition);
        this.slowCommit = Math.Max(this.slowCommit, Since(start));
        return hr >= 0;
    }

    /// <summary>Butun overlay'in saydamligi, 1 = opak. DWM birlestirirken uyguluyor, yeniden cizim gerekmiyor (Commit gerekiyor).</summary>
    internal void SetOpacity(float opacity)
    {
        ((delegate* unmanaged<IntPtr, float, int>)Vt(this.effect)[4])(this.effect, opacity);
        ((delegate* unmanaged<IntPtr, IntPtr, int>)Vt(this.root)[10])(this.root, opacity >= 1f ? IntPtr.Zero : this.effect);
    }

    /// <summary>Katmani gosterir ya da kaldirir; degisiklik olduysa true (Commit gerekiyor).</summary>
    internal bool Show(Layer layer, bool on)
    {
        on &= layer.Surface != IntPtr.Zero;
        if (layer.Shown == on) { return false; }
        ((delegate* unmanaged<IntPtr, IntPtr, int>)Vt(layer.Visual)[15])(layer.Visual, on ? layer.Surface : IntPtr.Zero);
        layer.Shown = on;
        return true;
    }

    /// <summary>Icindeki katmanlarla birlikte gosterir ya da kaldirir (kabi agactan cikararak); degistiyse true.</summary>
    internal bool ShowAll(Layer layer, bool on)
    {
        if (layer.Attached == on) { return false; }
        if (on) { ((delegate* unmanaged<IntPtr, IntPtr, int, IntPtr, int>)Vt(this.root)[16])(this.root, layer.Visual, 1, IntPtr.Zero); } // en alta
        else { ((delegate* unmanaged<IntPtr, IntPtr, int>)Vt(this.root)[17])(this.root, layer.Visual); }
        layer.Attached = on;
        return true;
    }

    /// <summary>Katmanin sol ust kosesi, pencere pikseli; degistiyse true (Commit gerekiyor).</summary>
    internal bool Move(Layer layer, int x, int y)
    {
        if (layer.At.X == x && layer.At.Y == y) { return false; }
        ((delegate* unmanaged<IntPtr, float, int>)Vt(layer.Visual)[4])(layer.Visual, x);
        ((delegate* unmanaged<IntPtr, float, int>)Vt(layer.Visual)[6])(layer.Visual, y);
        layer.At = new Point(x, y);
        return true;
    }

    /// <summary>
    ///     bits (yukaridan asagi, onceden alfayla carpilmis BGRA) goruntusunun changed parcasini katmana yukler. Boyut
    ///     degistiyse yuzey yeniden kuruluyor ve goruntunun tamami yukleniyor. false: aygit kayip, yeniden kurulmali.
    /// </summary>
    internal bool Upload(Layer layer, IntPtr bits, int stride, Size size, Rectangle changed)
    {
        if (layer.Surface == IntPtr.Zero || layer.Size != size)
        {
            if (layer.Surface != IntPtr.Zero) { Marshal.Release(layer.Surface); layer.Surface = IntPtr.Zero; }
            IntPtr s;
            if (((delegate* unmanaged<IntPtr, uint, uint, uint, uint, IntPtr*, int>)Vt(this.composition)[8])(this.composition, (uint)size.Width, (uint)size.Height, 87, 1, &s) < 0) { return false; }
            layer.Surface = s;
            layer.Size = size;
            layer.Shown = false;
            changed = new Rectangle(Point.Empty, size); // yeni yuzeyin ilk yazisi tamami olmali
        }

        changed.Intersect(new Rectangle(Point.Empty, size));
        if (changed.IsEmpty) { return true; }
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        var rect = new Rect { Left = changed.Left, Top = changed.Top, Right = changed.Right, Bottom = changed.Bottom };
        IntPtr texture;
        Point offset;
        int hr;
        fixed (Guid* id = &TextureId) { hr = ((delegate* unmanaged<IntPtr, Rect*, Guid*, IntPtr*, Point*, int>)Vt(layer.Surface)[3])(layer.Surface, &rect, id, &texture, &offset); }
        if (hr < 0) { return false; }
        var begun = Since(start);
        var box = new Box { Left = (uint)offset.X, Top = (uint)offset.Y, Right = (uint)(offset.X + changed.Width), Bottom = (uint)(offset.Y + changed.Height), Back = 1 };
        ((delegate* unmanaged<IntPtr, IntPtr, uint, Box*, IntPtr, uint, uint, void>)Vt(this.context)[48])(this.context, texture, 0, &box, bits + (changed.Top * stride) + (changed.Left * 4), (uint)stride, 0);
        Marshal.Release(texture);
        var copied = Since(start);
        hr = ((delegate* unmanaged<IntPtr, int>)Vt(layer.Surface)[4])(layer.Surface);
        var all = Since(start);
        if (all > this.slowUpload)
        {
            this.slowUpload = all;
            this.slowPixels = (long)changed.Width * changed.Height;
            this.slowParts = $"baslat {begun:0.0}, kopya {copied - begun:0.0}, bitir {all - copied:0.0}";
        }

        return hr >= 0;
    }

    public void Dispose()
    {
        foreach (var layer in this.extra)
        {
            if (layer.Surface != IntPtr.Zero) { Marshal.Release(layer.Surface); }
            if (layer.Visual != IntPtr.Zero) { Marshal.Release(layer.Visual); }
        }

        this.extra.Clear();
        foreach (var o in new[] { this.Terrain.Surface, this.Moving.Surface, this.Mark.Surface, this.Terrain.Visual, this.Moving.Visual, this.Mark.Visual, this.effect, this.root, this.target, this.composition, this.context, this.device })
        {
            if (o != IntPtr.Zero) { Marshal.Release(o); }
        }

        this.Terrain.Surface = this.Moving.Surface = this.Mark.Surface = IntPtr.Zero;
        this.Terrain.Visual = this.Moving.Visual = this.Mark.Visual = IntPtr.Zero;
        this.effect = this.root = this.target = this.composition = this.context = this.device = IntPtr.Zero;
    }
}
