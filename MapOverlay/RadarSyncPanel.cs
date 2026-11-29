namespace Poe2Map;

/// <summary>
///     "Flip radar" butonu, yaninda kisa aciklama ve radarin o anki durumu.
///
///     Radar Tab'a basilarak acilip kapaniyor ama oyunun haritasinin acik mi kapali mi
///     oldugunu okuyamiyoruz; ikisi ters dustuyse (exe oyun haritasi aciktayken baslatildi,
///     oyun Tab'i saymadi...) bu buton sadece radarin durumunu tersler. Oyuna dokunmaz.
///
///     Panel acikken radar onizleme icin hep gorunur, bu yuzden butona basinca ekranda bir
///     sey degismez; geri bildirim alt satirdaki durum yazisi. Yazi bir zamanlayiciyla
///     tazeleniyor ki tepsi menusunden cevrilince de dogru kalsin.
/// </summary>
internal sealed class RadarSyncPanel : Panel
{
    private readonly Func<bool> isOn;
    private readonly Label state = new();
    private readonly System.Windows.Forms.Timer refresh = new() { Interval = 400 };

    internal RadarSyncPanel(Func<bool> isOn, Action flip)
    {
        this.isOn = isOn;
        this.Size = new Size(330, 86);

        var button = new Button { Text = "Flip radar" };
        button.SetBounds(4, 2, 112, 30);
        button.Click += (_, _) =>
        {
            flip();
            this.Refresh_();
        };

        var hint = new Label
        {
            Text = "Use when the radar and the game's map are out of step. Only flips the radar, never touches the game.",
            AutoSize = false,
        };
        hint.SetBounds(126, 0, 204, 58);

        this.state.AutoSize = false;
        this.state.SetBounds(4, 64, 326, 18);

        this.Controls.AddRange(new Control[] { button, hint, this.state });

        this.refresh.Tick += (_, _) => this.Refresh_();
        this.refresh.Start();
        this.Refresh_();
    }

    private void Refresh_()
    {
        var on = this.isOn();
        this.state.Text = $"Radar is {(on ? "ON" : "OFF")}  (always shown while this is open)";
        this.state.ForeColor = on ? Color.ForestGreen : Color.DimGray;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { this.refresh.Dispose(); }
        base.Dispose(disposing);
    }
}
