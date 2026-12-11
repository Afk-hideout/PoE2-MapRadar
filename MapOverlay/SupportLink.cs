using System.Diagnostics;

namespace Poe2Map;

/// <summary>
///     Ayar penceresinin altindaki destek seridi: kisa not ve Patreon sayfasini tarayicida acan dugme.
/// </summary>
internal static class SupportLink
{
    internal const string Url = "https://www.patreon.com/c/afkhideout";

    internal const int Height = 40;

    internal static Panel Create()
    {
        var panel = new Panel { Dock = DockStyle.Bottom, Height = Height, Padding = new Padding(10, 6, 10, 6) };

        var note = new Label
        {
            Text = "AFK Hideout stays free. Support keeps it updated after every patch.",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = Color.DimGray,
        };

        var button = new Button
        {
            Text = "Support on Patreon",
            Dock = DockStyle.Right,
            Width = 170,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(255, 66, 77),
            ForeColor = Color.White,
            Cursor = Cursors.Hand,
        };
        button.FlatAppearance.BorderSize = 0;
        button.Click += (_, _) => Open();

        // yerlesim sirasi: once eklenen (not) en son yerlesir ve kalan alani doldurur
        panel.Controls.Add(note);
        panel.Controls.Add(button);
        return panel;
    }

    internal static void Open()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            CrashLog.Write("patreon sayfasi acilamadi", ex);
        }
    }
}
