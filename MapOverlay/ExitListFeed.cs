using System.Net.Http;

namespace Poe2Map;

/// <summary>
///     Uzak cikislarin listesi (important_tgt_files.txt). 12.12.2026 kullanici karari: "gordinin repoyu kullanalim".
///     Dosya bizim depomuza konmuyor; radar onu dogrudan Gordin'in GameHelper2 deposundan (Radar eklentisi,
///     Gordin ve Lafko) indirip %LOCALAPPDATA%\poe2-map altinda sakliyor. Gordin listeyi guncelledikce
///     kullanicilar da guncelini aliyor.
///
///     Sira: exe'nin yaninda dosya varsa o kullanilir, hic indirilmez. Yoksa saklanan kopya; yoksa ya da
///     12 saatten eskiyse arka planda yeniden indirilir. Indirilen metin once ayristiriliyor (bos ya da bozuksa
///     eski kopya kalir), sonra gecici dosyadan tek hamlede yerine konuyor. Inen liste o an ki alana da
///     uygulanir (TileExits.ListGeneration).
/// </summary>
internal static class ExitListFeed
{
    internal const string Url =
        "https://raw.githubusercontent.com/Gordin/GameHelper2/main/Plugins/Radar/important_tgt_files.txt";

    private const int MaxBytes = 2_000_000;
    private static readonly TimeSpan MaxAge = TimeSpan.FromHours(12);

    internal static void Start()
    {
        if (File.Exists(TileExits.LocalListPath))
        {
            CrashLog.Write("cikis listesi: exe yanindaki dosya kullaniliyor", null);
            return;
        }

        var cache = TileExits.CachePath;
        if (File.Exists(cache) && DateTime.UtcNow - File.GetLastWriteTimeUtc(cache) < MaxAge)
        {
            CrashLog.Write($"cikis listesi: saklanan kopya, {TileExits.RadarListCount} karo", null);
            return;
        }

        _ = Task.Run(DownloadAsync);
    }

    private static async Task DownloadAsync()
    {
        try
        {
            using var http = UpdateFeed.NewClient(TimeSpan.FromSeconds(20));
            http.MaxResponseContentBufferSize = MaxBytes;
            var text = await http.GetStringAsync(Url).ConfigureAwait(false);
            var count = TileExits.ParseList(text).Values.Sum(area => area.Count);
            if (count == 0) { throw new InvalidDataException("liste bos"); }

            var cache = TileExits.CachePath;
            Directory.CreateDirectory(Path.GetDirectoryName(cache)!);
            var temp = cache + ".yeni";
            await File.WriteAllTextAsync(temp, text).ConfigureAwait(false);
            File.Move(temp, cache, overwrite: true);
            TileExits.ReloadRadarList();
            CrashLog.Write($"cikis listesi indirildi (Gordin/GameHelper2): {count} karo", null);
        }
        catch (Exception ex)
        {
            CrashLog.Write("cikis listesi indirilemedi: " + ex.Message, null);
        }
    }
}
