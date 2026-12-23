using System.Globalization;

namespace Poe2Map;

/// <summary>
///     Loot sekmesi: yerdeki esyanin adi ve fiyati. Fiyat poe.ninja'dan (LootPrices). Varsayilan kapali.
///
///         loot        = acik/kapali
///         loot-lig    = Conquerors of Wraeclast   (poe.ninja'da guncel degilse LootPrices guncel lige gecer)
///         loot-esik   = 1                  esik, secili birim cinsinden
///         loot-birim  = divine             divine / chaos / exalted
///         loot-unique = acik               unique'lerin adi (fiyatsiz) yazilsin mi
/// </summary>
internal sealed partial class OverlaySettings
{
    internal bool LootEnabled { get; set; }

    internal string LootLeague { get; set; } = "Conquerors of Wraeclast";

    internal decimal LootThreshold { get; set; } = 1;

    internal string LootUnit { get; set; } = "divine";

    internal bool LootUniques { get; set; } = true;

    /// <summary>Izlenen unique adlari: etiketi kare icinde, oyuncudan ona yol (loot-izle satirlari).</summary>
    internal List<string> LootWatch { get; } = new();

    internal OverlayForm.LootStyle LootStyle => new(this.LootEnabled, (double)this.LootThreshold, this.LootUnit, this.LootUniques);

    private static void ReadLootLine(OverlaySettings settings, string key, string value)
    {
        switch (key)
        {
            case "loot": settings.LootEnabled = value.Equals("acik", StringComparison.OrdinalIgnoreCase); break;
            case "loot-lig" when value.Length > 0: settings.LootLeague = value; break;
            case "loot-esik" when decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var t) && t >= 0:
                settings.LootThreshold = t;
                break;
            case "loot-birim" when value is "divine" or "chaos" or "exalted": settings.LootUnit = value; break;
            case "loot-izle" when value.Length > 0 && !settings.LootWatch.Contains(value, StringComparer.OrdinalIgnoreCase):
                settings.LootWatch.Add(value);
                break;
            case "loot-unique": settings.LootUniques = !value.Equals("kapali", StringComparison.OrdinalIgnoreCase); break;
        }
    }

    private IEnumerable<string> LootLines()
    {
        yield return "";
        yield return "# Yerdeki esya adi + fiyati (Loot sekmesi); fiyat poe.ninja'dan";
        yield return $"loot        = {(this.LootEnabled ? "acik" : "kapali")}";
        yield return $"loot-lig    = {this.LootLeague}";
        yield return $"loot-esik   = {this.LootThreshold.ToString(CultureInfo.InvariantCulture)}";
        yield return $"loot-birim  = {this.LootUnit}";
        yield return $"loot-unique = {(this.LootUniques ? "acik" : "kapali")}";
        foreach (var name in this.LootWatch) { yield return $"loot-izle   = {name}"; }
    }
}
