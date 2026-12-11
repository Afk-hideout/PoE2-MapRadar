namespace Poe2Map;

/// <summary>
///     Cikis yollari (ayar penceresi, Paths sekmesi): ada gore ac/kapat. Her gorulen ad bir satir:
///
///         yol-acik   = The Bone Pits     yolu cizilir
///         yol-kapali = Stairs Down       hic cizilmez (yol, isaret, ad)
///
///     Ad degerde duruyor ki buyuk/kucuk harfi korunsun. Yeni gorulen ad varsayilan olarak acik.
/// </summary>
internal sealed partial class OverlaySettings
{
    private const string PathOnKey = "yol-acik";
    private const string PathOffKey = "yol-kapali";

    /// <summary>Bugune kadar gorulen cikis adlari (panelde listelenen).</summary>
    internal SortedSet<string> SeenPaths { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Haritada hic cizilmeyecek cikis adlari.</summary>
    internal HashSet<string> HiddenPaths { get; } = new(StringComparer.OrdinalIgnoreCase);

    private static void ReadPathLine(OverlaySettings settings, string key, string value)
    {
        if (value.Length == 0 || (key != PathOnKey && key != PathOffKey)) { return; }

        settings.SeenPaths.Add(value);
        if (key == PathOffKey) { settings.HiddenPaths.Add(value); }
    }

    private IEnumerable<string> PathLines()
    {
        yield return "";
        yield return "# Cikis yollari (Paths sekmesi): kapali olan haritada hic cizilmez";
        foreach (var name in this.SeenPaths)
        {
            yield return $"{(this.HiddenPaths.Contains(name) ? PathOffKey : PathOnKey)} = {name}";
        }
    }
}
