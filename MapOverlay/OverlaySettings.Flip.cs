namespace Poe2Map;

/// <summary>
///     "flip = F9": radari tersleyen kisayol (Keys adi; None = yok). Varsayilan 12.12.2026'da F8'den F9'a alindi
///     (kullanici istegi); kayitli bir tus varsa o kalir. Ayarlar > Radar > "Flip radar key" ile her tus secilebilir.
/// </summary>
internal sealed partial class OverlaySettings
{
    internal Keys FlipKey { get; set; } = Keys.F9;

    private static void ReadFlipLine(OverlaySettings settings, string key, string value)
    {
        if (key == "flip" && Enum.TryParse<Keys>(value, true, out var k)) { settings.FlipKey = k; }
    }
}