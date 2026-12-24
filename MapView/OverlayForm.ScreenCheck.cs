using System.Runtime.InteropServices;

namespace Poe2Map;

/// <summary>
///     Yeni ekrana basma yolunun kendi sinavi (24.12.2026): kendi cizdigimiz birkac opak pikselin rengi ekrandan geri
///     okunup karsilastiriliyor ve sonuc gunluge yaziliyor ("ekran sinavi: 9/10"). Bir kullanici "overlay gorunmuyor"
///     dediginde ilk bakilacak satir. Yalnizca kendi piksellerimizin yeri okunuyor; hicbir goruntu saklanmiyor.
///
///     Dort bakista piksellerin en cok dortte biri bizimkine benziyorsa goruntu o bilgisayarda ekrana cikmiyor demektir:
///     eski yola geciliyor. HDR ekranda Windows ayni rengi baska parlaklikta geri verebiliyor; o yuzden ton yetiyor.
/// </summary>
internal sealed partial class OverlayForm
{
    private const int ScreenChecks = 4;
    private long screenCheckGapMs = 20_000;

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr window);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr window, IntPtr dc);

    [DllImport("gdi32.dll")]
    private static extern uint GetPixel(IntPtr dc, int x, int y);

    private int screenChecks;
    private int screenSamples;
    private int screenAlike;
    private long nextScreenCheck;

    /// <summary>Kare birkac kezdir degismiyorken cagriliyor (renk okunurken goruntu kaymasin). Bir kez tutunca bir daha bakilmiyor.</summary>
    private void CheckScreen(FrameCanvas frame)
    {
        var now = Environment.TickCount64;
        if (this.screenChecks >= ScreenChecks || now < this.nextScreenCheck || this.opacity < 1f) { return; }

        // Goruntu pencereden buyuk; pencereye dusenler.
        var window = new Rectangle(-this.contentAt.X, -this.contentAt.Y, this.ClientSize.Width, this.ClientSize.Height);
        var samples = frame.Samples(10).Where(s => window.Contains(s.At)).ToList();
        if (samples.Count < 3) { return; }

        this.nextScreenCheck = now + this.screenCheckGapMs;
        this.screenChecks++;
        var origin = new Point(this.Bounds.X + this.contentAt.X, this.Bounds.Y + this.contentAt.Y);
        Task.Run(() =>
        {
            var dc = GetDC(IntPtr.Zero);
            var seen = samples.ConvertAll(s => (Screen: GetPixel(dc, origin.X + s.At.X, origin.Y + s.At.Y), Ours: s.Color));
            ReleaseDC(IntPtr.Zero, dc);
            var same = seen.Count(s => Near(s.Screen, s.Ours));
            var alike = seen.Count(s => Near(s.Screen, s.Ours) || SameTint(s.Screen, s.Ours));
            this.screenSamples += seen.Count;
            this.screenAlike += alike;
            if (same * 2 >= samples.Count) { this.screenChecks = ScreenChecks; }
            CrashLog.Write($"ekran sinavi: {same}/{samples.Count} piksel ekranda, {alike} benzer ({this.DrawingPath})", null);
            if (this.screenChecks < ScreenChecks || this.screenAlike * 4 > this.screenSamples || !this.IsHandleCreated) { return; }
            this.BeginInvoke(() =>
            {
                if (this.composer is not null) { this.UseOldDrawing($"ekran sinavi: {this.screenAlike}/{this.screenSamples} benzer"); }
            });
        });
    }

    /// <summary>Ayni ton, baska parlaklik.</summary>
    private static bool SameTint(uint screen, uint ours)
    {
        if (screen == uint.MaxValue) { return false; } // ekranin disi

        double r = screen & 255, g = (screen >> 8) & 255, b = (screen >> 16) & 255;
        double x = (ours >> 16) & 255, y = (ours >> 8) & 255, z = ours & 255;
        var size = Math.Sqrt(((r * r) + (g * g) + (b * b)) * ((x * x) + (y * y) + (z * z)));
        return size > 0 && ((r * x) + (g * y) + (b * z)) / size > 0.995;
    }

    /// <summary>GetPixel 0x00BBGGRR veriyor, bizimki 0x00RRGGBB; renk donusumu icin kucuk pay.</summary>
    private static bool Near(uint screen, uint ours) =>
        Math.Abs((int)(screen & 255) - (int)((ours >> 16) & 255)) <= 6 &&
        Math.Abs((int)((screen >> 8) & 255) - (int)((ours >> 8) & 255)) <= 6 &&
        Math.Abs((int)((screen >> 16) & 255) - (int)(ours & 255)) <= 6;
}
