namespace Poe2Map;

/// <summary>
///     Ayar penceresi (Radar ve Atlas sekmeleri): harita cizgisi (renk, kalinlik) ve canavar simgeleri
///     (<see cref="MonsterPanel"/>). Degisiklik aninda haritaya uygulaniyor,
///     "Tamam"a basmak gerekmiyor; pencere kapaninca diske yaziliyor.
/// </summary>
internal sealed class SettingsForm : Form
{
    private readonly OverlaySettings settings;
    private readonly Action apply;
    private readonly Button colorButton = new();
    private readonly NumericUpDown thicknessBox = new();
    private readonly NumericUpDown transparencyBox = new();
    private readonly TabControl tabs = new();

    internal void ShowAtlas() => this.tabs.SelectedIndex = 1;

    internal SettingsForm(OverlaySettings settings, Action apply, OverlayForm overlay)
    {
        this.settings = settings;
        this.apply = apply;

        this.Text = "PoE2 Map Radar - Settings";
        this.FormBorderStyle = FormBorderStyle.FixedToolWindow;
        this.StartPosition = FormStartPosition.Manual;
        this.Location = new Point(20, 120);
        this.MaximizeBox = false;
        this.MinimizeBox = false;
        this.TopMost = true;

        var colorLabel = new Label { Text = "Line colour", AutoSize = true };
        colorLabel.SetBounds(16, 20, 100, 20);

        this.colorButton.SetBounds(130, 14, 110, 28);
        this.colorButton.FlatStyle = FlatStyle.Flat;
        this.colorButton.BackColor = settings.LineColor;
        this.colorButton.Click += (_, _) => this.PickColor();

        var thicknessLabel = new Label { Text = "Line thickness", AutoSize = true };
        thicknessLabel.SetBounds(16, 60, 100, 20);

        this.thicknessBox.SetBounds(130, 56, 110, 24);
        this.thicknessBox.Minimum = 1;
        this.thicknessBox.Maximum = OverlayForm.MaxThickness;
        this.thicknessBox.Value = Math.Clamp(settings.Thickness, 1, OverlayForm.MaxThickness);
        this.thicknessBox.ValueChanged += (_, _) =>
        {
            this.settings.Thickness = (int)this.thicknessBox.Value;
            this.apply();
        };

        var transparencyLabel = new Label { Text = "Map transparency", AutoSize = true };
        transparencyLabel.SetBounds(16, 100, 110, 20);

        this.transparencyBox.SetBounds(130, 96, 80, 24);
        this.transparencyBox.Minimum = 0;
        this.transparencyBox.Maximum = 100;
        this.transparencyBox.Value = Math.Clamp(settings.Transparency, 0, 100);
        this.transparencyBox.ValueChanged += (_, _) =>
        {
            this.settings.Transparency = (int)this.transparencyBox.Value;
            this.apply();
        };

        var percentLabel = new Label { Text = "%", AutoSize = true };
        percentLabel.SetBounds(this.transparencyBox.Right + 4, 100, 20, 20);

        var monsters = new MonsterPanel(settings, apply) { Location = new Point(12, 132) };
        var radar = new RadarSyncPanel(() => overlay.RadarOn, overlay.FlipRadar) { Location = new Point(12, monsters.Bottom + 10) };
        var updates = new CheckBox { AutoSize = true, Location = new Point(16, radar.Bottom + 10), Text = "Check for updates at start", Checked = settings.CheckUpdates };
        updates.CheckedChanged += (_, _) => this.settings.CheckUpdates = updates.Checked;

        var flipLabel = new Label { Text = "Flip radar key", AutoSize = true, Location = new Point(16, updates.Bottom + 14) };
        var flipKey = new HotKeyBox(settings.FlipKey, k => { settings.FlipKey = k; apply(); }, allowMouse: true);
        flipKey.SetBounds(130, updates.Bottom + 10, 110, 24);
        var flipHint = new Label
        {
            Text = "click it, then press any key or mouse button",
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Location = new Point(flipKey.Right + 8, updates.Bottom + 14),
        };

        var radarPage = new TabPage("Radar") { UseVisualStyleBackColor = true };
        radarPage.Controls.AddRange(new Control[]
        {
            colorLabel, this.colorButton, thicknessLabel, this.thicknessBox, transparencyLabel, this.transparencyBox,
            percentLabel, monsters, radar, updates, flipLabel, flipKey, flipHint,
        });

        var atlas = new AtlasPage(settings, overlay, apply) { Location = new Point(0, 0) };
        var atlasPage = new TabPage("Atlas") { UseVisualStyleBackColor = true };
        atlasPage.Controls.Add(atlas);

        this.tabs.Dock = DockStyle.Fill;
        this.tabs.TabPages.Add(radarPage);
        this.tabs.TabPages.Add(atlasPage);

        var pathsPage = new TabPage("Paths") { UseVisualStyleBackColor = true };
        pathsPage.Controls.Add(new PathPanel(settings, apply) { Size = new Size(480, 515) });
        this.tabs.TabPages.Add(pathsPage);

        var mechanicsPage = new TabPage("Mechanics") { UseVisualStyleBackColor = true };
        mechanicsPage.Controls.Add(new MechanicsPanel(settings, apply) { Size = new Size(480, 480) });
        this.tabs.TabPages.Add(mechanicsPage);

        var lootPage = new TabPage("Loot") { UseVisualStyleBackColor = true };
        lootPage.Controls.Add(new LootPanel(settings, apply) { Size = new Size(550, 450) });
        this.tabs.TabPages.Add(lootPage);

        this.Controls.Add(this.tabs);
        this.Controls.Add(SupportLink.Create()); // sonra eklenen alt serit once yerlesir, sekmeler kalani doldurur

        this.ClientSize = new Size(
            Math.Max(radar.Right + 12, atlas.Width) + 8,
            Math.Max(Math.Max(flipKey.Bottom + 12, atlas.Height), 515) + 28 + SupportLink.Height);
        this.FormClosed += (_, _) => this.settings.Save();
    }

    private void PickColor()
    {
        using var dialog = new ColorDialog { Color = this.settings.LineColor, FullOpen = true };
        if (dialog.ShowDialog(this) != DialogResult.OK) { return; }

        this.settings.LineColor = dialog.Color;
        this.colorButton.BackColor = dialog.Color;
        this.apply();
    }
}
