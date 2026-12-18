using System.Globalization;

namespace Poe2Map;

/// <summary>Atlas ayarlari: boyama acik/kapali, halka yaricapi, bulununca uyari verilecek haritalar, biome basina renk.</summary>
internal sealed partial class OverlaySettings
{
    internal bool AtlasColoring { get; set; } = true;

    internal int AtlasRing { get; set; } = 10;

    /// <summary>Atlasta bulununca uyari kutusu cikan harita adlari, virgulle ayrilmis.</summary>
    internal string AtlasAlerts { get; set; } = "";

    internal Color[] BiomeColors { get; } = (Color[])OverlayForm.DefaultBiomeColors.Clone();

    /// <summary>Atlas acikken yalnizca lig dugumlerini gosteren kisayol (17.12.2026, kullanici istegi: F7); None = yok.</summary>
    internal Keys AtlasLeagueKey { get; set; } = Keys.F7;

    /// <summary>"atlas = acik 18" ya da "biome3 = #1E9E3A".</summary>
    private static void ReadAtlasLine(OverlaySettings settings, string key, string value)
    {
        if (key == "atlas")
        {
            foreach (var part in value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (int.TryParse(part, out var ring)) { settings.AtlasRing = Math.Clamp(ring, 4, 60); }
                else { settings.AtlasColoring = !part.StartsWith("kapali", StringComparison.OrdinalIgnoreCase); }
            }
        }
        else if (key == "atlas-uyari")
        {
            settings.AtlasAlerts = value;
        }
        else if (key == "atlas-lig-tusu" && Enum.TryParse<Keys>(value, true, out var league))
        {
            settings.AtlasLeagueKey = league;
        }
        else if (key.StartsWith("biome") && int.TryParse(key[5..], out var id) &&
                 id >= 0 && id < settings.BiomeColors.Length &&
                 int.TryParse(value.TrimStart('#'), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
        {
            settings.BiomeColors[id] = Color.FromArgb(255, (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
        }
    }

    private IEnumerable<string> AtlasLines()
    {
        yield return "";
        yield return "# Atlas: boyama ve halka yaricapi, bulununca uyari verilecek haritalar, sonra biome renkleri";
        yield return $"atlas    = {(this.AtlasColoring ? "acik" : "kapali")} {this.AtlasRing}";
        yield return $"atlas-uyari = {this.AtlasAlerts}";
        yield return $"atlas-lig-tusu = {this.AtlasLeagueKey}";
        for (var i = 0; i < this.BiomeColors.Length; i++)
        {
            var c = this.BiomeColors[i];
            yield return $"biome{i,-3} = #{c.R:X2}{c.G:X2}{c.B:X2}";
        }
    }
}
