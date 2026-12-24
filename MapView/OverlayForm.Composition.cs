using System.Runtime.InteropServices;

namespace Poe2Map;

/// <summary>
///     Karenin ekrana basilmasi (24.12.2026). Iki yol var:
///
///       YENI: pencerenin kendi yuzeyi yok (WS_EX_NOREDIRECTIONBITMAP). Zemin ekran kartinda ayri bir katman, harita
///       kayarken yalnizca yeri degisiyor; geri kalan her sey FrameCanvas'a ciziliyor ve sadece degisen dikdortgenler
///       yukleniyor (CompositionPresenter). Hicbir sey degismediyse ekrana dokunulmuyor.
///
///       ESKI: siyah saydamlik anahtarli pencere, her karede butun ekran GDI ile. Yeni yol kurulamazsa ya da kullanici
///       ayarlardan isterse. Cizim kodu (PaintFrame) iki yolda da ayni.
/// </summary>
internal sealed partial class OverlayForm
{
    private const int WsExNoRedirectionBitmap = 0x00200000;
    private const uint LwaAlpha = 0x2;

    /// <summary>Kac ayni kareden sonra ekran duragan sayiliyor ve duraganken kareler arasi sure.</summary>
    private const int StillFrames = 12;
    private const long StillFrameMs = 33;

    internal const int MaxTransparency = 80;
    internal const int MinRate = 15;
    internal const int MaxRate = 120;
    internal const int DefaultRate = 80;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetLayeredWindowAttributes(IntPtr window, uint key, byte alpha, uint flags);

    private CompositionPresenter? composer;
    private FrameCanvas? canvas;
    private bool compatibility;
    private float opacity = 1f;

    private bool terrainInFrame;

    private int lostCount;
    private long lostSince;

    private readonly record struct FrameLook(
        PlayerPos? Player, PointF Center, float Cos, float Sin, bool Map, Size Size, UiFinder.Projector? Atlas);

    private FrameLook lastLook;
    private bool frameDirty = true;
    private int stillFrames;
    private long lastFrameTick;

    /// <summary>Gunluk icin: su an hangi yolla ciziliyor.</summary>
    internal string DrawingPath => this.composer is null ? "eski (GDI)" : "yeni (DirectComposition)";

    /// <summary>
    ///     Butun overlay'in saydamligi, yuzde. En cok %80: tamamen saydam pencere "radar calismiyor" sanilir.
    ///     Iki yolda da pencereleri birlestiren DWM uyguluyor; olculen ek yuk yok.
    /// </summary>
    internal void SetTransparency(int percent)
    {
        var wanted = (100 - Math.Clamp(percent, 0, MaxTransparency)) / 100f;
        if (wanted == this.opacity) { return; }

        this.opacity = wanted;
        if (this.composer is { } c)
        {
            c.SetOpacity(wanted);
            c.Commit();
        }
        else
        {
            this.Opacity = wanted;
        }
    }

    /// <summary>Saniyedeki en cok kare. Ekranin yenilenmesine yuvarlaniyor (60 Hz ekranda 60, 30, 20...).</summary>
    internal void SetMaxRate(int perSecond) => this.minStepMs = 800.0 / Math.Clamp(perSecond, MinRate, MaxRate);

    /// <summary>Eski cizim yolu: overlay'in hic gorunmedigi bilgisayarlar icin (ayar penceresi). Aninda uygulanir.</summary>
    internal void SetCompatibility(bool on)
    {
        if (this.compatibility == on) { return; }

        this.compatibility = on;
        if (on)
        {
            this.UseOldDrawing("ayarlardan istendi");
        }
        else if (this.composer is null && this.StartComposer())
        {
            this.Opacity = 1;
            this.TransparencyKey = Color.Empty;
            if (this.IsHandleCreated) { this.RecreateHandle(); }
        }
    }

    /// <summary>Ekran karti aygitini kurar. false: eski yol kullanilacak.</summary>
    private bool StartComposer()
    {
        this.composer = CompositionPresenter.TryCreate(out var why);
        this.Profile.Extra = this.composer is { } fresh ? fresh.TakeSlowest : null;
        this.DoubleBuffered = this.composer is null; // yeni yolda pencereye GDI ile cizilmiyor, 8 MB'lik tampon bosuna
        this.frameDirty = true;
        CrashLog.Write(this.composer is null ? $"cizim yolu: eski (GDI), sebep: {why}" : "cizim yolu: yeni (DirectComposition)", null);
        return this.composer is not null;
    }

    /// <summary>Pencere (yeniden) yaratildi: yeni yolda goruntu ona baglaniyor.</summary>
    private void AttachComposer()
    {
        if (this.composer is not { } c) { return; }

        // Tiklamalarin alttaki oyuna gecmesi icin pencere "layered" kaliyor; o da ancak bir alfa verilince gorunuyor.
        SetLayeredWindowAttributes(this.Handle, 0, 255, LwaAlpha);
        var why = c.Attach(this.Handle);
        if (why.Length > 0)
        {
            // Pencere yaratilirken yeniden yaratilamaz; bir sonraki iletide.
            this.BeginInvoke(() => this.UseOldDrawing(why));
            return;
        }

        c.SetOpacity(this.opacity);
        c.Commit();
        this.frameDirty = true;
    }

    private void UseOldDrawing(string why)
    {
        CrashLog.Write($"cizim yolu: eski (GDI), sebep: {why}", null);
        this.FreeComposer();
        this.DoubleBuffered = true;
        this.TransparencyKey = Color.Black;
        this.Opacity = this.opacity;
        if (this.IsHandleCreated) { this.RecreateHandle(); }
    }

    private void FreeComposer()
    {
        this.composer?.Dispose();
        this.composer = null;
        this.canvas?.Dispose();
        this.canvas = null;
        this.FreeTiles();
    }

    /// <summary>Aygit kayboldu (surucu guncellendi ya da sifirlandi): yeniden kur; art arda olursa eski yola gec.</summary>
    private void RecoverComposer()
    {
        var now = Environment.TickCount64;
        if (now - this.lostSince > 60_000)
        {
            this.lostSince = now;
            this.lostCount = 0;
        }

        this.composer?.Dispose();
        if (++this.lostCount > 3 || !this.StartComposer())
        {
            this.UseOldDrawing("aygit kayboldu");
            return;
        }

        this.canvas?.Forget();
        this.AttachComposer();
    }

    /// <summary>Cizilecek bir sey olmayan kareyi bosaltir: eski yolda siyah = saydam, yeni yolda goruntu zaten bos.</summary>
    private void ClearFrame(Graphics g)
    {
        if (this.composer is null) { g.Clear(Color.Black); }
    }

    /// <summary>
    ///     Yeni yolda bir adim. Haritada: oyuncu yurudukce katmanlar kaydiriliyor (Slide), icerik ContentMs'de bir
    ///     yenileniyor. Atlasta ve ekrana cakili seylerde: kaydiysa hemen ciziliyor. Son kareler birebir ayniysa cizim
    ///     seyreltiliyor; ilk harekette hemen tam hiza donuyor.
    /// </summary>
    private void ComposeStep(CompositionPresenter c)
    {
        var moved = this.LookChanged();
        var since = Environment.TickCount64 - this.lastFrameTick;
        var wait = this.stillFrames >= RestFrames ? RestMs : this.slides ? ContentMs : this.stillFrames >= StillFrames ? StillFrameMs : 0;
        if (!this.frameDirty && since < wait && (!moved || this.Slide(c))) { return; }

        this.ComposeFrame(c);
    }

    /// <summary>Oyuncu, harita, pencere ya da atlas son adimdan beri kipirdadi mi?</summary>
    private bool LookChanged()
    {
        var size = this.ClientSize;
        var panel = this.atlasPanel;
        var atlas = GameLog.AtlasOpen == false || panel == 0 || this.handle == IntPtr.Zero
            ? null
            : UiFinder.ChildProjector(this.handle, panel, size.Width, size.Height);
        var look = new FrameLook(this.Player, this.LiveCenter, this.LiveCos, this.LiveSin, this.mapOpen, size, atlas);
        var moved = look != this.lastLook;
        this.lastLook = look;
        return moved;
    }

    /// <summary>Yeni yolda icerigin yeniden cizildigi kare: ciz, degiseni yukle, tek seferde ekrana ver.</summary>
    private void ComposeFrame(CompositionPresenter c)
    {
        var size = this.ClientSize;
        if (size.Width <= 0 || size.Height <= 0) { return; }
        var room = new Size(size.Width + (2 * SlideMargin), size.Height + (2 * SlideMargin));
        if (this.canvas is null || this.canvas.Size != room)
        {
            this.canvas?.Dispose();
            this.canvas = new FrameCanvas(room);
        }

        this.frameDirty = false;
        this.lastFrameTick = Environment.TickCount64;
        this.terrainInFrame = false;
        this.PlaceContent();
        using (var g = this.canvas.Begin())
        using (var e = new PaintEventArgs(g, new Rectangle(Point.Empty, size)))
        {
            // Cizim kodu pencere koordinatlariyla calisiyor; goruntu pencerenin contentAt noktasinda duruyor.
            g.TranslateTransform(-this.contentAt.X, -this.contentAt.Y);
            this.PaintFrame(e);
        }

        this.slides = this.terrainInFrame && !this.screenItems;

        var t = PaintProfile.Now;
        var ok = true;
        var changed = false;
        foreach (var part in this.canvas.End())
        {
            ok &= c.Upload(c.Moving, this.canvas.Bits, this.canvas.Stride, room, part);
            changed = true;
        }

        if (this.terrainInFrame && this.MapMatrix() is { } m)
        {
            changed |= this.PlaceTiles(c, m);
            m.Dispose();
        }

        changed |= c.Move(c.Moving, this.contentAt.X, this.contentAt.Y);
        changed |= c.ShowAll(c.Terrain, this.terrainInFrame);
        changed |= c.Show(c.Moving, true);
        changed |= this.ShowMark(c);
        if (changed) { ok &= c.Commit(); }

        this.stillFrames = changed ? 0 : this.stillFrames + 1;
        if (this.stillFrames == 4) { this.CheckScreen(this.canvas); }
        this.Profile.Add(PaintProfile.Present, t);
        this.Profile.AddPixels(this.canvas.ChangedPixels, (long)room.Width * room.Height);
        if (!ok) { this.RecoverComposer(); }
    }
}
