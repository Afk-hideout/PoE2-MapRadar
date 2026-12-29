using System.Globalization;

namespace Poe2Map;

/// <summary>
///     Haritanin ayarlari: cizgi rengi/kalinligi ve nadirlik basina canavar simgeleri.
///     Diskte duruyor ki exe her acildiginda yeniden secmek gerekmesin.
///
///         %LOCALAPPDATA%\poe2-map\mapoverlay-ayar.txt
///
///     Dosya elle de duzenlenebilir; bozuk satir varsayilani bozmuyor.
/// </summary>
internal sealed partial class OverlaySettings
{
    internal Color LineColor { get; set; } = Color.FromArgb(120, 170, 190);

    internal int Thickness { get; set; } = 2;

    /// <summary>"guncelleme = acik / kapali": acilista GitHub'da yeni surum var mi diye bakilsin mi (OverlayContext.Update.cs).</summary>
    internal bool CheckUpdates { get; set; } = true;

    /// <summary>Nadirlik basina simge gorunur mu. Sira: <see cref="OverlayForm.RarityNames"/>.</summary>
    internal bool[] MonsterVisible { get; } = { true, true, true, true };

    /// <summary>Nadirlik basina simge capi (piksel). Sira: <see cref="OverlayForm.RarityNames"/>.</summary>
    internal int[] MonsterSize { get; } =
    {
        OverlayForm.DefaultIconSize, OverlayForm.DefaultIconSize,
        OverlayForm.DefaultIconSize, OverlayForm.DefaultIconSize,
    };

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "poe2-map", "mapoverlay-ayar.txt");

    internal static OverlaySettings Load()
    {
        var settings = new OverlaySettings();
        try
        {
            if (!File.Exists(FilePath)) { return settings; }

            foreach (var raw in File.ReadAllLines(FilePath))
            {
                var split = raw.IndexOf('=');
                if (split <= 0) { continue; }

                var key = raw[..split].Trim().ToLowerInvariant();
                var value = raw[(split + 1)..].Trim();
                // Bozuk tek satir geri kalanini dusurmesin: eskiden ilk hatada okuma biterdi ve sonraki ilk Save()
                // (yeni simge gorulunce otomatik) dosyayi o satirdan sonrasi varsayilan olarak yazardi.
                try { ReadLine(settings, key, value); }
                catch (Exception ex) { CrashLog.Write($"ayar satiri okunamadi: {key}", ex); }
            }
        }
        catch (Exception ex)
        {
            // Bozuk dosya varsayilanlarla acilmayi engellemesin.
            CrashLog.Write("ayar dosyasi okunamadi", ex);
        }

        return settings;
    }

    private static void ReadLine(OverlaySettings settings, string key, string value)
    {
        switch (key)
        {
            case "renk" when int.TryParse(value.TrimStart('#'), NumberStyles.HexNumber,
                CultureInfo.InvariantCulture, out var rgb):
                settings.LineColor = Color.FromArgb(255, (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
                break;
            case "guncelleme":
                settings.CheckUpdates = !value.Equals("kapali", StringComparison.OrdinalIgnoreCase);
                break;
            case "kalinlik" when int.TryParse(value, out var t):
                settings.Thickness = Math.Clamp(t, 1, OverlayForm.MaxThickness);
                break;
            default:
                ReadMonsterLine(settings, key, value);
                ReadAtlasLine(settings, key, value);
                ReadPathLine(settings, key, value);
                ReadAutoKeyLine(settings, key, value);
                ReadFlipLine(settings, key, value);
                ReadLootLine(settings, key, value);
                ReadIconLine(settings, key, value);
                ReadWarLine(settings, key, value);
                ReadDrawingLine(settings, key, value);
                break;
        }
    }

    /// <summary>
    ///     "normal = acik 8" satiri: nadirlik adi = gorunurluk + simge capi. Iki parca
    ///     da istege bagli ve sirasi onemsiz; sayi capi, yazi gorunurlugu belirliyor.
    /// </summary>
    private static void ReadMonsterLine(OverlaySettings settings, string key, string value)
    {
        var rarity = Array.FindIndex(
            OverlayForm.RarityNames,
            n => string.Equals(n, key, StringComparison.OrdinalIgnoreCase));
        if (rarity < 0) { return; }

        foreach (var part in value.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (int.TryParse(part, out var size))
            {
                settings.MonsterSize[rarity] = Math.Clamp(size, OverlayForm.MinIconSize, OverlayForm.MaxIconSize);
            }
            else
            {
                settings.MonsterVisible[rarity] = !part.StartsWith("kapali", StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    internal void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);

            var lines = new List<string>
            {
                "# PoE2 Harita ayari",
                $"renk     = #{this.LineColor.R:X2}{this.LineColor.G:X2}{this.LineColor.B:X2}",
                $"kalinlik = {this.Thickness}",
                $"guncelleme = {(this.CheckUpdates ? "acik" : "kapali")}",
                "",
                "# Canavar simgeleri: acik/kapali ve cap (piksel)",
            };

            for (var i = 0; i < OverlayForm.RarityNames.Length; i++)
            {
                var name = OverlayForm.RarityNames[i].ToLowerInvariant();
                lines.Add($"{name,-8} = {(this.MonsterVisible[i] ? "acik" : "kapali")} {this.MonsterSize[i]}");
            }

            lines.AddRange(this.AtlasLines());
            lines.AddRange(this.PathLines());
            lines.AddRange(this.AutoKeyLines());
            lines.AddRange(this.IconLines());
            lines.AddRange(this.LootLines());
            lines.AddRange(this.WarLines());
            lines.AddRange(this.DrawingLines());
            lines.Add("");
            lines.Add("# Radari tersleyen kisayol");
            lines.Add($"flip = {this.FlipKey}");
            File.WriteAllLines(FilePath, lines);
        }
        catch
        {
            // Kaydedilemezse bu oturumda yine gecerli; bir sonraki acilista varsayilana doner.
        }
    }
}
