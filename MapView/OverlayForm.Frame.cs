using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Poe2Map;

/// <summary>
///     Kare temposu (12.12.2026).
///
///     Eskiden her sey 16 ms'lik bir WinForms zamanlayicisindaydi. Windows onu 15.6 ms'lik saat
///     tikine yuvarliyor: bu makinede olculen aralik 31 ms (36 Hz), oyun ise saniyede 200+ kare
///     ciziyor (oyuncu konumu 4.5 ms'de bir degisiyor). Overlay her 31 ms'de bir siciyor, oyunun
///     haritasina gore yururken titriyordu.
///
///     Simdi ayri bir is parcacigi DwmFlush'ta (ekranin bir sonraki birlestirmesi) bekliyor ve
///     arayuz is parcacigina TEK adim gonderiyor; onceki adim bitmeden yenisi gonderilmiyor, yani
///     birikme yok. Adimda okuma ve cizim birlikte (Invalidate + Update): her birlestirmede taze
///     bir kare. En sik minStepMs'de bir; overlay gizliyken 50 ms'de bir - oyuna donulunce hemen
///     gorunsun diye tamamen durmuyor. Eski zamanlayici yalnizca bekci: is parcacigi bir sebeple
///     durursa adimlar 100 ms'de bir surer.
/// </summary>
internal sealed partial class OverlayForm
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmFlush();

    [DllImport("winmm.dll")]
    private static extern uint timeBeginPeriod(uint period);

    /// <summary>
    ///     Iki adim arasi en kisa sure: 60 Hz ekranda her birlestirme (60 kare), 144 Hz'de ikide bir (72),
    ///     240 Hz'de ucte bir (80). 6 ms denendi: bir adim ~6 ms surdugu icin 240 Hz'de adimlar 8 ve 12 ms
    ///     arasinda gidip geliyordu (ortalama 72, duzensiz); sabit aralik gozde daha puruzsuz.
    /// </summary>
    /// <remarks>Ayarlardan degisebiliyor (SetMaxRate); buradaki varsayilan saniyede ~80 kare.</remarks>
    private double minStepMs = 10.0;

    private const int HiddenStepMs = 50;
    private const long WatchdogMs = 100;

    internal readonly PaintProfile Profile = new();

    private int stepQueued;
    private volatile bool paceFast;
    private long lastStepTick;

    /// <summary>
    ///     Son cizilen kare bos muydu (harita kapali, atlas yok, yazi yok). Oyle ise ve yeni kare de
    ///     bos olacaksa cizim atlaniyor: pencere zaten saydam, her karede siyaha boyayip ekrana
    ///     basmak (kare basina ~5 ms) bosa islemci.
    /// </summary>
    private bool lastFrameEmpty;

    /// <summary>
    ///     WinForms cift tamponu (14.12.2026): varsayilan ust siniri 225x96 piksel. Overlay ondan buyuk oldugu icin
    ///     WinForms her karede pencere boyunda gecici bir tampon aciyor (1920x1080'de 8 MB DIB; ilk yazista
    ///     isletim sistemi her sayfayi sifirliyor) ve kare sonunda atiyordu. Sinir en buyuk ekran kadar olunca
    ///     tek tampon her karede yeniden kullaniliyor. Olculen (1920x1080, zemin kopyasi + ekrana basma):
    ///     kare basina 6.1 ms -> 2.3 ms. Her kare butun pencereyi kendisi boyuyor (zemin kopyasi ya da
    ///     siyah), eski karenin artigi kalmaz.
    /// </summary>
    private static void FitPaintBuffer(Size size)
    {
        var max = BufferedGraphicsManager.Current.MaximumBuffer;
        if ((long)size.Width * size.Height <= (long)max.Width * max.Height) { return; }

        BufferedGraphicsManager.Current.MaximumBuffer = new Size(Math.Max(max.Width, size.Width + 1), Math.Max(max.Height, size.Height + 1));
    }

    protected override void OnClientSizeChanged(EventArgs e)
    {
        FitPaintBuffer(this.ClientSize);
        base.OnClientSizeChanged(e);
    }

    private void StartPacer()
    {
        // DwmFlush beklemezse yedek bekleme Sleep ile; 1 ms hassasiyet yalnizca bu sureci etkiliyor.
        timeBeginPeriod(1);

        this.timer.Interval = (int)WatchdogMs;
        this.timer.Tick += (_, _) =>
        {
            if (Environment.TickCount64 - Interlocked.Read(ref this.lastStepTick) >= WatchdogMs) { this.Step(); }
        };
        this.timer.Start();

        new Thread(this.PacerLoop) { IsBackground = true, Name = "kare temposu" }.Start();
    }

    private void PacerLoop()
    {
        var last = Stopwatch.GetTimestamp();
        while (!this.IsDisposed)
        {
            if (!this.paceFast)
            {
                Thread.Sleep(HiddenStepMs);
            }
            else
            {
                var before = Stopwatch.GetTimestamp();
                var waited = DwmFlush() == 0 && Ms(Stopwatch.GetTimestamp() - before) > 0.5;

                // DWM beklemediyse (birlestirme kapali ya da hata) dongu bos yere donmesin.
                if (!waited) { Thread.Sleep(2); }
                if (Ms(Stopwatch.GetTimestamp() - last) < this.minStepMs) { continue; }
            }

            last = Stopwatch.GetTimestamp();
            this.QueueStep();
        }
    }

    private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    /// <summary>Bu kare bos mu olacak: hizalama yok, yazi yok, harita cizilmiyor, atlas gorunmuyor.</summary>
    private bool LooksEmpty()
    {
        if (this.calibrating || this.NoticeShowing || this.favours.Length > 0 || this.runeshapeRows.Length > 0) { return false; }
        if (this.terrain is not null && this.Player is not null && !(this.HideWhenMapClosed && !this.mapOpen)) { return false; }

        // Atlas yalnizca paneli biliniyorsa ve gorunurse cizilir; gorunurluk ucuz bir zincir okumasi.
        // Oyunun gunlugu atlas kapali diyorsa o okuma da yok.
        if (GameLog.AtlasOpen == false || this.atlasHidden) { return true; }
        var h = this.handle;
        var panel = this.atlasPanel;
        if (h == IntPtr.Zero || panel == 0 || this.atlasBuilt.Count == 0) { return true; }

        var size = this.ClientSize;
        return UiFinder.ChildProjector(h, panel, size.Width, size.Height) is not { Visible: true };
    }

    private void QueueStep()
    {
        if (!this.IsHandleCreated || this.IsDisposed) { return; }
        if (Interlocked.Exchange(ref this.stepQueued, 1) == 1) { return; }

        // Tutamac henuz yok ya da pencere kapandi (ObjectDisposedException de bu turden).
        try { this.BeginInvoke(this.Step); }
        catch (InvalidOperationException) { Volatile.Write(ref this.stepQueued, 0); }
    }

    /// <summary>Bir kare: oyundan oku, pencereyi oyuna oturt, gorunurlugu izle, ciz.</summary>
    private void Step()
    {
        try
        {
            var t = PaintProfile.Now;
            this.ReadLive();
            this.Profile.Add(PaintProfile.Read, t);

            t = PaintProfile.Now;
            this.TrackGameWindow();
            this.FollowGameFocus();
            this.Profile.Add(PaintProfile.Window, t);

            var visible = this.Visible;
            if (visible && !(this.lastFrameEmpty && this.LooksEmpty()))
            {
                t = PaintProfile.Now;
                if (this.composer is not { } composer)
                {
                    this.Invalidate();
                    this.Update();
                    this.Profile.Add(PaintProfile.Paint, t);
                }
                else
                {
                    this.ComposeStep(composer);
                    this.Profile.Add(PaintProfile.Paint, t);
                }
            }

            this.paceFast = visible;
            this.Profile.Step(visible);
        }
        finally
        {
            Interlocked.Exchange(ref this.lastStepTick, Environment.TickCount64);
            Volatile.Write(ref this.stepQueued, 0);
        }
    }
}
