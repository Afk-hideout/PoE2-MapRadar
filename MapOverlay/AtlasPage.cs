namespace Poe2Map;

/// <summary>
///     Ayar penceresinin Atlas sekmesi: biome renkleri, arama, hedef secimi. Arama kutusuna harita ya da
///     biome adi yazilinca oyunda yalnizca eslesenler isaretleniyor; listede bir haritaya
///     cift tiklamak onu hedeflere ekliyor (cikarmak "Remove target" ile; cift tikla cikarmak kazara
///     siliniyordu). Birden fazla hedef olabilir, her birine ayri renkte rota ciziliyor; secilen hedefler
///     listenin en ustunde.
/// </summary>
internal sealed class AtlasPage : UserControl
{
    private sealed record Row((int, int) Cell, string Text)
    {
        public override string ToString() => this.Text;
    }

    private readonly OverlaySettings settings;
    private readonly OverlayForm overlay;
    private readonly TextBox search = new();
    private readonly ListBox results = new();
    private readonly Label status = new();
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 1500 };
    private Action? saveAlerts;

    internal AtlasPage(OverlaySettings settings, OverlayForm overlay, Action apply)
    {
        this.settings = settings;
        this.overlay = overlay;

        this.Size = new Size(560, 505);

        var coloring = new CheckBox { Text = "Colour maps by biome", AutoSize = true, Checked = settings.AtlasColoring };
        coloring.Location = new Point(12, 10);
        coloring.CheckedChanged += (_, _) => { settings.AtlasColoring = coloring.Checked; apply(); };

        var ringLabel = new Label { Text = "Ring size", AutoSize = true, Location = new Point(12, 40) };
        var ring = new NumericUpDown { Minimum = 4, Maximum = 60, Value = Math.Clamp(settings.AtlasRing, 4, 60) };
        ring.SetBounds(90, 36, 60, 24);
        ring.ValueChanged += (_, _) => { settings.AtlasRing = (int)ring.Value; apply(); };
        this.Controls.AddRange(new Control[] { coloring, ringLabel, ring });

        for (var i = 0; i < AtlasLayout.BiomeNames.Length; i++)
        {
            var id = i;
            var button = new Button { FlatStyle = FlatStyle.Flat, BackColor = settings.BiomeColors[id] };
            button.SetBounds(12, 70 + (i * 29), 34, 24);
            button.Click += (_, _) =>
            {
                using var dialog = new ColorDialog { Color = settings.BiomeColors[id], FullOpen = true };
                if (dialog.ShowDialog(this) != DialogResult.OK) { return; }
                settings.BiomeColors[id] = dialog.Color;
                button.BackColor = dialog.Color;
                apply();
            };

            var name = new Label { Text = AtlasLayout.BiomeNames[id], AutoSize = true, Cursor = Cursors.Hand };
            name.Location = new Point(52, 74 + (i * 29));
            name.Click += (_, _) => this.search.Text = AtlasLayout.BiomeNames[id];
            this.Controls.AddRange(new Control[] { button, name });
        }

        var searchLabel = new Label { Text = "Search map or biome name", AutoSize = true, Location = new Point(180, 12) };
        this.search.SetBounds(180, 34, 280, 24);
        this.search.Text = overlay.AtlasQuery;
        this.search.TextChanged += (_, _) =>
        {
            overlay.SetAtlasSearch(this.search.Text);
            this.Fill();
        };

        var clearSearch = new Button { Text = "Clear" };
        clearSearch.SetBounds(468, 32, 80, 28);
        clearSearch.Click += (_, _) => this.search.Clear();

        this.results.SetBounds(180, 68, 368, 262);
        this.results.IntegralHeight = false;
        this.results.DoubleClick += (_, _) =>
        {
            if (this.results.SelectedItem is Row row) { overlay.AddAtlasTarget(row.Cell); this.Fill(); }
        };

        var set = new Button { Text = "Add target" };
        set.SetBounds(180, 394, 120, 30);
        set.Click += (_, _) => this.PickTarget();

        var clear = new Button { Text = "Remove target" };
        clear.SetBounds(308, 394, 120, 30);
        clear.Click += (_, _) =>
        {
            if (this.results.SelectedItem is Row row) { overlay.RemoveAtlasTarget(row.Cell); }
            this.Fill();
        };

        var clearAll = new Button { Text = "Clear all" };
        clearAll.SetBounds(436, 394, 112, 30);
        clearAll.Click += (_, _) => { overlay.ClearAtlasTargets(); this.Fill(); };

        this.saveAlerts = AtlasAlertInput.Attach(this, settings, overlay, apply, 180, 336, 368);

        this.status.SetBounds(12, 450 - 20, 536, 36);

        this.Controls.AddRange(new Control[] { searchLabel, this.search, clearSearch, this.results, set, clear, clearAll, this.status });

        var leagueLabel = new Label { Text = "League view key", AutoSize = true, Location = new Point(12, 478) };
        var leagueKey = new HotKeyBox(settings.AtlasLeagueKey, k => { settings.AtlasLeagueKey = k; apply(); }, allowMouse: true);
        leagueKey.SetBounds(130, 474, 110, 24);
        var leagueHint = new Label
        {
            Text = "atlas open: league nodes only",
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Location = new Point(248, 478),
        };
        this.Controls.AddRange(new Control[] { leagueLabel, leagueKey, leagueHint });

        this.timer.Tick += (_, _) => this.Fill();
        this.timer.Start();
        this.Fill();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            this.saveAlerts?.Invoke();
            this.timer.Dispose();
        }
        base.Dispose(disposing);
    }

    private void PickTarget()
    {
        if (this.results.SelectedItem is not Row row) { return; }
        this.overlay.AddAtlasTarget(row.Cell);
        this.Fill();
    }

    /// <summary>Listeyi tazeler: tamamlanmamis eslesenler, en yakini ustte.</summary>
    private void Fill()
    {
        var all = this.overlay.Atlas.All();
        var tree = this.overlay.AtlasTree;
        var query = this.search.Text.Trim();
        var targets = this.overlay.AtlasTargets.ToHashSet();

        // secilen hedefler aramadan bagimsiz, en ustte
        var rows = all
            .Where(n => targets.Contains((n.X, n.Y)) ||
                        (!n.Completed && !n.Failed && (query.Length == 0 || AtlasModel.Matches(n, query))))
            .Select(n => (n, chosen: targets.Contains((n.X, n.Y)), before: AtlasModel.Route(tree, (n.X, n.Y)).Count - 1))
            .OrderByDescending(t => t.chosen)
            .ThenBy(t => t.before < 0 ? int.MaxValue : t.before)
            .ThenBy(t => t.n.Name)
            .Take(300)
            .Select(t => new Row(
                (t.n.X, t.n.Y),
                $"{(t.chosen ? "> " : "")}{t.n.Name}  -  {AtlasLayout.BiomeName(t.n.Biome)}  -  " +
                (t.before < 0 ? "no known route" : $"{t.before} maps before") +
                // Player Hideout odulu (OverlayForm.AtlasHideouts.cs); dugum atlasta henuz okunmadiysa bilinmiyor
                (AtlasHideout.IsHideout(t.n) ? $"  -  {this.overlay.HideoutRewardText((t.n.X, t.n.Y)) ?? "reward not read yet"}" : "")))
            .ToList();

        var same = rows.Count == this.results.Items.Count &&
                   rows.Select(r => r.Text).SequenceEqual(this.results.Items.Cast<Row>().Select(r => r.Text));
        if (!same)
        {
            var selected = (this.results.SelectedItem as Row)?.Cell;
            var top = this.results.TopIndex;
            this.results.BeginUpdate();
            this.results.Items.Clear();
            this.results.Items.AddRange(rows.Cast<object>().ToArray());
            var index = rows.FindIndex(r => r.Cell == selected);
            if (index >= 0) { this.results.SelectedIndex = index; }
            if (top < rows.Count) { this.results.TopIndex = top; }
            this.results.EndUpdate();
        }

        this.status.Text = all.Count == 0
            ? "Open the atlas in game once."
            : $"{all.Count} maps seen (pan the atlas to see more). Completed and failed maps are not listed. " +
              "Double-click a map to add it as a target.";
    }
}
