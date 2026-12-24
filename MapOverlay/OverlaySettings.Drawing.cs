namespace Poe2Map;

/// <summary>Overlay'in ekrana nasil basildigi: saydamlik, en cok kare/sn, eski cizim yolu (OverlayForm.Composition.cs).</summary>
internal sealed partial class OverlaySettings
{
    /// <summary>Butun overlay'in saydamligi, yuzde (0 = opak).</summary>
    internal int Transparency { get; set; }

    /// <summary>Saniyede en cok kac kare; zayif bilgisayarda dusurmek yuku azaltir.</summary>
    internal int MaxRate { get; set; } = OverlayForm.DefaultRate;

    /// <summary>Overlay hic gorunmuyorsa: ekran karti yerine eski GDI yolu.</summary>
    internal bool OldDrawing { get; set; }

    private static void ReadDrawingLine(OverlaySettings settings, string key, string value)
    {
        switch (key)
        {
            case "saydamlik" when int.TryParse(value, out var fade):
                settings.Transparency = Math.Clamp(fade, 0, OverlayForm.MaxTransparency);
                break;
            case "kare" when int.TryParse(value, out var rate):
                settings.MaxRate = Math.Clamp(rate, OverlayForm.MinRate, OverlayForm.MaxRate);
                break;
            case "eski-cizim":
                settings.OldDrawing = value.Equals("acik", StringComparison.OrdinalIgnoreCase);
                break;
        }
    }

    private IEnumerable<string> DrawingLines() =>
    [
        "",
        "# Cizim: saydamlik (%), en cok kare/sn, eski cizim yolu (overlay gorunmuyorsa acik)",
        $"saydamlik = {this.Transparency}",
        $"kare = {this.MaxRate}",
        $"eski-cizim = {(this.OldDrawing ? "acik" : "kapali")}",
    ];
}
