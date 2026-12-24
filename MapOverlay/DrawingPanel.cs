namespace Poe2Map;

/// <summary>Radar sekmesinin sag ust kosesi: saydamlik, en cok kare/sn ve eski cizim yolu. Degisiklik aninda uygulaniyor.</summary>
internal sealed class DrawingPanel : Panel
{
    internal DrawingPanel(OverlaySettings settings, Action apply)
    {
        this.Size = new Size(300, 80);

        var fade = Box(0, OverlayForm.MaxTransparency, 5, settings.Transparency, 0);
        fade.ValueChanged += (_, _) => { settings.Transparency = (int)fade.Value; apply(); };
        var rate = Box(OverlayForm.MinRate, OverlayForm.MaxRate, 5, settings.MaxRate, 27);
        rate.ValueChanged += (_, _) => { settings.MaxRate = (int)rate.Value; apply(); };
        var old = new CheckBox { Text = "Old drawing (if the overlay is invisible or flickers)", AutoSize = true, Location = new Point(3, 55), Checked = settings.OldDrawing };
        old.CheckedChanged += (_, _) => { settings.OldDrawing = old.Checked; apply(); };

        this.Controls.AddRange([Caption("Transparency %", 0), fade, Caption("Max updates per second", 27), rate, old]);
    }

    private static Label Caption(string text, int top) => new() { Text = text, AutoSize = true, Location = new Point(0, top + 4) };

    private static NumericUpDown Box(int min, int max, int step, int value, int top) => new()
    {
        Minimum = min,
        Maximum = max,
        Increment = step,
        Value = Math.Clamp(value, min, max),
        Bounds = new Rectangle(165, top, 60, 24),
    };
}
