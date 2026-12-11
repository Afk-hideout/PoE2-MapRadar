namespace Poe2Map;

/// <summary>"flip = F8": radari tersleyen kisayol (Keys adi; None = yok).</summary>
internal sealed partial class OverlaySettings
{
    internal Keys FlipKey { get; set; } = Keys.F8;

    private static void ReadFlipLine(OverlaySettings settings, string key, string value)
    {
        if (key == "flip" && Enum.TryParse<Keys>(value, true, out var k)) { settings.FlipKey = k; }
    }
}