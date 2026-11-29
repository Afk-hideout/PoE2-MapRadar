namespace Poe2Map;

/// <summary>
///     Ayarsiz haritanin giris noktasi. Pencere yok; butun is <see cref="OverlayContext"/>
///     icinde donuyor (tepsi simgesi + overlay). Uygulama kendi adiyla, oldugu yerden
///     calisir - kopyalanma, yeniden adlandirma, gizlenme yok. Tek istisna kullanicinin onayladigi
///     guncelleme: yeni exe ayni klasorde eskisinin yerine ayni adla gecer (UpdateApply).
///
///     Tek ornek: ayni anda iki kopya calisirsa iki overlay ust uste biner. Adlandirilmis
///     mutex ikinci calismayi sessizce durduruyor.
/// </summary>
internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // Guncelleme adimi (UpdateApply): eski surumun kapanmasini bekledigi icin tek ornek mutex'inden once.
        if (UpdateApply.Run(args)) { return; }

        // Ayni surec icin tek ornek; mutex adi surece ozel.
        using var single = new Mutex(true, @"Local\Poe2Map.MapOverlay", out var owned);
        if (!owned) { return; }

        // Yakalanmayan her hata diske yazilsin; pencere olmadigi icin sessiz cokme
        // baska turlu gorulemez. Arayuz is parcacigindaki tek bir gecici okuma hatasi
        // da uygulamayi oldurmesin - harita kaybolmasin. %LOCALAPPDATA%\poe2-map\mapoverlay.log
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => CrashLog.Write("arayuz", e.Exception);
        AppDomain.CurrentDomain.UnhandledException +=
            (_, e) => CrashLog.Write("surec", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            CrashLog.Write("gorev", e.Exception);
            e.SetObserved();
        };

        CrashLog.Write("basladi", null);
        ApplicationConfiguration.Initialize();
        Application.Run(new OverlayContext());
        CrashLog.Write("normal kapandi", null);
    }
}
