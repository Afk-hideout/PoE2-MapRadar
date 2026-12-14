using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Poe2Map;

/// <summary>
///     Overlay'in ne zaman gorunecegi ve z-sirasinda nasil en ustte tutulacagi.
///
///     Iki ayri sorun var ve ikisi de kullaniciya "radar bir sure kayboluyor" diye yansiyor:
///
///       1. ODAK. Overlay yalnizca oyun on plandayken gorunur. Odak bir an baska yere giderse
///          (bildirim, Alt+Tab animasyonu) hemen kapanip acilmasin: gizleme 200 ms gecikmeli,
///          gosterme aninda. Ayar paneli aciksa (PanelOpen) oyun on planda olmasa da gorunur kaliyor.
///
///       2. Z-SIRASI. Penceredeki WS_EX_TOPMOST biti zamanla siliniyor (silenin kim oldugu
///          bilinmiyor). Bit gidince overlay "gorunur" ama OYUNUN ALTINDA kalir: cizim yapiyor,
///          ekranda yok; oyun her one geldiginde overlay'in ustune cikar ve overlay'i geri getiren
///          bir sey yok. Bu yuzden bit YA DA sira bozulursa
///          (oyun bizim ustumuzde) her 250 ms'de ve gosterilmeden hemen once geri konuyor; her duzeltme
///          gunluge, o anki on plan pencerenin sinifi ve sureciyle yaziliyor ki silenin kim oldugu
///          anlasilsin.
/// </summary>
internal sealed partial class OverlayForm
{
    // Overlay asla etkinlesmesin: gosterilirken oyunun odagini calmasin, kapanan bir pencerenin ardindan sistem onu
    // "siradaki pencere" diye one getirmesin. Aksi halde overlay etkin pencere olup (on plan = overlay, oyun degil)
    // kendini gizliyor, oyun odagi geri alinca yeniden gosteriyor ve odak bu ikisi arasinda gidip geliyor.
    private const int WsExNoActivate = 0x08000000;

    protected override bool ShowWithoutActivation => true;

    private const int WsExTopMost = 0x8;
    private const uint SwpNoSize = 0x1;
    private const uint SwpNoMove = 0x2;
    private const uint SwpNoActivate = 0x10;
    private const uint GwHwndPrev = 3;
    private static readonly IntPtr HwndTopMost = new(-1);

    private const long HideAfterMs = 200;

    /// <summary>Cizilecek bir sey kalmayinca pencerenin gizlenmesi icin beklenen sure (kisa bosluklarda kapanip acilmasin).</summary>
    private const long EmptyHideMs = 500;

    private long unfocusedSince;
    private long emptySince;
    private long lastVisibilityLog;
    private long nextTopMostCheck;
    private long lastTopMostLog;
    private int topMostRestores;

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint command);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder text, int maxCount);

    /// <summary>Penceredeki gercek WS_EX_TOPMOST biti (Form.TopMost ozelligi degil: o, bit silinse de true kalir).</summary>
    internal bool IsTopMostNow => this.IsHandleCreated && (GetWindowLong(this.Handle, GwlExStyle) & WsExTopMost) != 0;

    /// <summary>Bit ya da sira bozuldugu icin geri koydugumuz toplam sayi (durum satirinda gosteriliyor).</summary>
    internal int TopMostRestores => this.topMostRestores;

    /// <summary>
    ///     Harita yalnizca oyun on plandayken gorunsun. Alt+Tab ile baska bir
    ///     pencereye gecildiginde overlay onunde durmasin.
    ///
    ///     Kalibrasyon kipinde gizlemiyoruz: o sirada MapView on planda oluyor ve
    ///     harita gorunmezse ayar yapilamaz.
    /// </summary>
    private void FollowGameFocus()
    {
        var foreground = GetForegroundWindow();
        var gameActive = this.gameWindow != IntPtr.Zero && foreground == this.gameWindow;
        var wanted = this.calibrating || this.PanelOpen || gameActive;

        // Cizilecek bir sey yoksa (Tab haritasi ve atlas kapali, yazi yok) pencere de gizleniyor. Saydam da olsa
        // gorunen tam ekran pencere oyunun ekrana dogrudan basmasini engelliyor, DWM her karede birlestiriyor:
        // 14.12.2026 olcum (RTX 3080, 239 Hz) ekran kartinda DWM radar acikken %26-31, radar kapaliyken %16;
        // oyuncu FPS dususu bildirdi. Son kare bos cizildikten sonra (pencere saydamken) gizleniyor, yani yeniden
        // gosterilince eski kare bir an gorunmuyor.
        var now = Environment.TickCount64;
        var empty = !this.calibrating && this.lastFrameEmpty && this.LooksEmpty();
        if (!empty) { this.emptySince = 0; }
        else if (this.emptySince == 0) { this.emptySince = now; }
        var idle = empty && now - this.emptySince >= EmptyHideMs;

        // Gizlemek yavas, gostermek aninda: Alt+Tab animasyonu ya da kisa bir bildirim odagi bir an alirsa
        // overlay her seferinde kapanip acilmasin (bir kapat/ac DWM'nin oyunu yeniden birlestirmesine de yol aciyor).
        if (wanted) { this.unfocusedSince = 0; }
        else if (this.unfocusedSince == 0) { this.unfocusedSince = now; }

        var shouldShow = !idle && (wanted || (this.Visible && now - this.unfocusedSince < HideAfterMs));

        // Gosterilecekse ya da gorunuyorsa en ustte oldugundan emin ol; gosterilmeden hemen once zorla.
        if (shouldShow) { this.EnsureTopMost(force: !this.Visible); }

        if (this.Visible == shouldShow) { return; }

        this.Visible = shouldShow;

        // Gunluk dolmasin: kapat/ac hizla tekrarlanirsa (asil aranan durum) satirlar 300 ms'de bir.
        if (now - this.lastVisibilityLog < 300) { return; }
        this.lastVisibilityLog = now;
        CrashLog.Write($"overlay {(shouldShow ? "gosterildi" : "gizlendi")}: " +
                       $"onplan {(gameActive ? "oyun" : OwnsWindow(foreground) ? "kendi pencere" : "baska pencere")}  " +
                       $"panel {(this.PanelOpen ? "acik" : "kapali")}{(idle ? "  cizilecek bir sey yok" : "")}", null);
    }

    /// <summary>
    ///     Overlay'i en ustte tutar: TOPMOST biti silinmisse ya da oyun penceresi bizim ustumuzdeyse
    ///     SetWindowPos(HWND_TOPMOST) ile geri koyar. Etkinlestirmez, tasimaz, boyutlamaz.
    /// </summary>
    private void EnsureTopMost(bool force)
    {
        if (!this.IsHandleCreated) { return; }

        var now = Environment.TickCount64;
        if (!force && now < this.nextTopMostCheck) { return; }
        this.nextTopMostCheck = now + 250;

        var flagMissing = !this.IsTopMostNow;
        var belowGame = !flagMissing && this.gameWindow != IntPtr.Zero && IsBelow(this.Handle, this.gameWindow);
        if (!flagMissing && !belowGame) { return; }

        SetWindowPos(this.Handle, HwndTopMost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
        this.topMostRestores++;

        if (now - this.lastTopMostLog < 1000) { return; }
        this.lastTopMostLog = now;

        var foreground = GetForegroundWindow();
        var who = foreground == this.gameWindow ? "oyun" : OwnsWindow(foreground) ? "kendi pencere" : Describe(foreground);
        CrashLog.Write($"overlay {(flagMissing ? "en ustte degildi (TOPMOST biti yoktu)" : "oyunun altindaydi")}, duzeltildi " +
                       $"({this.topMostRestores}. kez): onplan {who}  panel {(this.PanelOpen ? "acik" : "kapali")}  " +
                       $"gorunur {this.Visible}", null);
    }

    /// <summary>window, other'in altinda mi (z sirasinda yukari dogru yururken other bulunur)?</summary>
    private static bool IsBelow(IntPtr window, IntPtr other)
    {
        var current = GetWindow(window, GwHwndPrev);
        for (var i = 0; i < 400 && current != IntPtr.Zero; i++)
        {
            if (current == other) { return true; }
            current = GetWindow(current, GwHwndPrev);
        }

        return false;
    }

    private static bool OwnsWindow(IntPtr window) =>
        GetWindowThreadProcessId(window, out var pid) != 0 && pid == (uint)Environment.ProcessId;

    /// <summary>
    ///     "sinif (surec)" biciminde kisa tanim. Pencere BASLIGI bilerek yok: baska uygulamalarin
    ///     belge/sekme adlari diske yazilan gunluge girmesin.
    /// </summary>
    private static string Describe(IntPtr window)
    {
        if (window == IntPtr.Zero) { return "yok"; }

        var cls = new StringBuilder(128);
        GetClassName(window, cls, cls.Capacity);

        var process = "?";
        try
        {
            if (GetWindowThreadProcessId(window, out var pid) != 0)
            {
                using var p = Process.GetProcessById((int)pid);
                process = p.ProcessName;
            }
        }
        catch
        {
            // surec bu arada kapanmis olabilir
        }

        return $"{cls} ({process})";
    }
}
