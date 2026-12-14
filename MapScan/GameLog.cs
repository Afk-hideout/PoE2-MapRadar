using System.Text;
using System.Text.RegularExpressions;

namespace Poe2Map;

/// <summary>
///     Su anki alanin kimligi, oyunun kendi gunlugunden (oyun klasorunde logs\Client.txt): oyun her
///     alana giriste 'Generating level 75 area "IncursionTemple" with seed ...' yaziyor. Bellekten
///     okunmuyor; ofseti yok, patchte kaymaz.
///
///     Radar listesi (important_tgt_files.txt) alan kimligine gore ayrilmis. 13.12.2026'ya kadar
///     ayrim atlaniyordu ve baska alanlarda da kullanilan karolar her yerde eslesiyordu: Atziri's
///     Temple'da (IncursionTemple) Venom Crypts'in (G3_4) "Quest close - passive effects" kaydi
///     zindan sunaklarinin hepsiyle eslesti, 36 yol ve etiket. Gunluk bulunamazsa kimlik bilinmez ve
///     liste eskisi gibi butun alanlarla eslesir.
///
///     Atlas acik mi: oyun atlasi acinca "[SCENE] Set Source [Atlas]", kapatinca "[SCENE] Set Source [(null)]"
///     ve ardindan bulunulan alanin adini yaziyor (14.12.2026 canli: 17 acilis, kapanislar dahil hepsi
///     yazilmis). Son "(null)" olmayan kaynak "Atlas" ise atlas acik; radar atlasi yalnizca o zaman okuyor.
/// </summary>
internal static class GameLog
{
    /// <summary>Ilk okumada sondan geriye bakilan en fazla bayt (son alan satiri bundan eskiyse bilinmez).</summary>
    private const int FirstScanBytes = 8 << 20;

    private static readonly Regex Generating = new(@"Generating level \d+ area ""([^""]+)""(?: with seed (\d+))?", RegexOptions.CultureInvariant);
    private static readonly Regex Scene = new(@"\[SCENE\] Set Source \[([^\]\r\n]*)\]", RegexOptions.CultureInvariant);
    private static readonly object Gate = new();

    private static IntPtr pathHandle;
    private static string? path;
    private static long position = -1;
    private static string? areaId;
    private static string? instance;
    private static int generation;
    private static bool? atlasOpen;

    /// <summary>Son girilen alanin kimligi (G3_4, MapLostTowers, IncursionTemple); bilinmiyorsa null.</summary>
    internal static string? AreaId
    {
        get { lock (Gate) { return areaId; } }
    }

    /// <summary>
    ///     Son girilen alan ornegi: kimlik ve tohum ("MapDeforestation|679249595"). Portalla ayni haritaya donuste ayni
    ///     kalir, yeni acilan haritada degisir; bilinmiyorsa null.
    /// </summary>
    internal static string? Instance
    {
        get { lock (Gate) { return instance; } }
    }

    /// <summary>Atlas ekrani acik mi (gunlukten); gunluk bulunamadiysa ya da sahne satiri yoksa null.</summary>
    internal static bool? AtlasOpen
    {
        get { lock (Gate) { return atlasOpen; } }
    }

    /// <summary>Alan kimligi her degistiginde artar.</summary>
    internal static int Generation => Volatile.Read(ref generation);

    /// <summary>Gunluge eklenen yeni satirlari okur; yeni bir alan satiri varsa AreaId degisir.</summary>
    internal static void Poll(IntPtr handle)
    {
        lock (Gate)
        {
            try
            {
                var file = LogPath(handle);
                if (file is null) { return; }
                if (file != path) { path = file; position = -1; }

                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var length = stream.Length;

                // Ilk okuma ya da gunluk silinip yeniden baslamis: sondan geriye en son alan satiri.
                if (position < 0 || length < position) { position = Math.Max(0, length - FirstScanBytes); }
                if (length <= position) { return; }

                var buffer = new byte[length - position];
                stream.Position = position;
                stream.ReadExactly(buffer);

                // Yarim kalan son satir bir sonraki okumaya kalir.
                var end = Array.LastIndexOf(buffer, (byte)'\n');
                if (end < 0) { return; }
                position += end + 1;

                var text = Encoding.UTF8.GetString(buffer, 0, end + 1);
                var scene = Scene.Matches(text).LastOrDefault(m => m.Groups[1].Value != "(null)");
                if (scene is not null) { atlasOpen = scene.Groups[1].Value == "Atlas"; }

                var matches = Generating.Matches(text);
                if (matches.Count == 0) { return; }

                var last = matches[^1];
                var id = last.Groups[1].Value;
                instance = $"{id}|{last.Groups[2].Value}";
                if (id == areaId) { return; }
                areaId = id;
                Interlocked.Increment(ref generation);
            }
            catch
            {
                // Gunluk yok ya da okunamadi: kimlik oldugu gibi kalir.
            }
        }
    }

    /// <summary>Oyun exe'sinin klasorundeki logs\Client.txt (Steam, standalone ve Epic ayni duzende).</summary>
    private static string? LogPath(IntPtr handle)
    {
        if (handle == pathHandle && path is not null) { return path; }

        var size = 1024;
        var name = new StringBuilder(size);
        if (!Native.QueryFullProcessImageName(handle, 0, name, ref size)) { return null; }

        var folder = Path.GetDirectoryName(name.ToString());
        if (folder is null) { return null; }

        var file = Path.Combine(folder, "logs", "Client.txt");
        if (!File.Exists(file)) { return null; }

        pathHandle = handle;
        return file;
    }
}
