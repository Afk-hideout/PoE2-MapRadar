namespace Poe2Map;

/// <summary>
///     Loot sekmesi: yerdeki esyanin adi ve fiyati (OverlayForm.Loot.cs). Lig, esik ve birim burada secilir;
///     fiyatlar poe.ninja'dan indirilir (LootPrices). Unique'lerin fiyati yok, yalniz adi yazilir.
/// </summary>
internal sealed class LootPanel : Panel
{
    private static readonly string[] Units = { "divine", "chaos", "exalted" };

    internal LootPanel(OverlaySettings settings, Action apply)
    {
        var enabled = new CheckBox { Text = "Show valuable items on the ground (name + price)", Checked = settings.LootEnabled, AutoSize = false };
        enabled.SetBounds(16, 14, 480, 24);

        var leagueLabel = new Label { Text = "League", AutoSize = true };
        leagueLabel.SetBounds(16, 52, 60, 20);
        var league = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, Text = settings.LootLeague };
        league.SetBounds(80, 48, 250, 24);
        league.Items.Add(settings.LootLeague);

        var thresholdLabel = new Label { Text = "Show items worth at least", AutoSize = true };
        thresholdLabel.SetBounds(16, 90, 160, 20);
        var threshold = new NumericUpDown
        {
            DecimalPlaces = 2, Minimum = 0, Maximum = 100_000, Increment = 0.5m,
            Value = Math.Clamp(settings.LootThreshold, 0, 100_000),
        };
        threshold.SetBounds(180, 87, 90, 24);
        var unit = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        unit.Items.AddRange(Units);
        unit.SelectedItem = Units.Contains(settings.LootUnit) ? settings.LootUnit : "divine";
        unit.SetBounds(278, 87, 90, 24);

        var uniques = new CheckBox { Text = "Always show unique items, even below the threshold", Checked = settings.LootUniques, AutoSize = false };
        uniques.SetBounds(16, 126, 480, 24);

        var watchLabel = new Label { Text = "Watched uniques: label in a red frame, with a path to it (part of the name is enough)", AutoSize = false };
        watchLabel.SetBounds(16, 160, 520, 20);
        var watchName = new TextBox { AutoCompleteMode = AutoCompleteMode.SuggestAppend, AutoCompleteSource = AutoCompleteSource.CustomSource };
        watchName.SetBounds(16, 184, 330, 24);
        var watchAdd = new Button { Text = "Add" };
        watchAdd.SetBounds(354, 183, 80, 26);
        var watchList = new ListBox { IntegralHeight = false };
        watchList.SetBounds(16, 214, 330, 86);
        watchList.Items.AddRange(settings.LootWatch.ToArray());
        var watchRemove = new Button { Text = "Remove" };
        watchRemove.SetBounds(354, 214, 80, 26);

        void Watch()
        {
            settings.LootWatch.Clear();
            settings.LootWatch.AddRange(watchList.Items.Cast<string>());
            apply();
        }

        void AddWatch()
        {
            var text = watchName.Text.Trim();
            if (text.Length > 0 && !watchList.Items.Cast<string>().Contains(text, StringComparer.OrdinalIgnoreCase))
            {
                watchList.Items.Add(text);
                Watch();
            }

            watchName.Clear();
        }

        watchAdd.Click += (_, _) => AddWatch();
        watchName.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) { return; }
            e.SuppressKeyPress = true;
            AddWatch();
        };
        watchRemove.Click += (_, _) =>
        {
            if (watchList.SelectedIndex < 0) { return; }
            watchList.Items.RemoveAt(watchList.SelectedIndex);
            Watch();
        };

        var status = new Label { AutoSize = false, ForeColor = SystemColors.GrayText };
        status.SetBounds(16, 312, 520, 22);

        var hint = new Label { AutoSize = false, ForeColor = SystemColors.GrayText };
        hint.SetBounds(16, 340, 520, 100);
        hint.Text = "Prices come from poe.ninja (the exchange rates of the chosen league) and refresh every 30 minutes. " +
                    "This is the only thing the radar downloads; nothing is sent about you.\n\n" +
                    "Items without a price on poe.ninja (rares, magic items, normal gear) are not shown. " +
                    "Unique items are named from their picture, even when unidentified, and priced when poe.ninja knows them.";

        void Changed()
        {
            settings.LootEnabled = enabled.Checked;
            settings.LootLeague = league.Text.Trim().Length > 0 ? league.Text.Trim() : settings.LootLeague;
            settings.LootThreshold = threshold.Value;
            settings.LootUnit = (string)(unit.SelectedItem ?? "divine");
            settings.LootUniques = uniques.Checked;
            apply();
        }

        enabled.CheckedChanged += (_, _) => Changed();
        league.SelectedIndexChanged += (_, _) => Changed();
        league.Leave += (_, _) => Changed();
        threshold.ValueChanged += (_, _) => Changed();
        var lastUnit = (string)(unit.SelectedItem ?? "divine");
        unit.SelectedIndexChanged += (_, _) =>
        {
            // Esik secili birim cinsinden: birim degisince ayni degeri koruyacak sekilde cevrilir.
            var now = (string)(unit.SelectedItem ?? "divine");
            var converted = threshold.Value / (decimal)LootPrices.PerDivine(lastUnit) * (decimal)LootPrices.PerDivine(now);
            lastUnit = now;
            threshold.Value = Math.Clamp(Math.Round(converted, 2), threshold.Minimum, threshold.Maximum);
            Changed();
        };
        uniques.CheckedChanged += (_, _) => Changed();

        var timer = new System.Windows.Forms.Timer { Interval = 1000 };
        timer.Tick += (_, _) =>
        {
            status.Text = LootPrices.Status;
            if (watchName.AutoCompleteCustomSource.Count == 0 && LootPrices.UniqueNames() is { Length: > 0 } uniqueNames)
            {
                watchName.AutoCompleteCustomSource.AddRange(uniqueNames);
            }

            foreach (var name in LootPrices.Leagues)
            {
                if (!league.Items.Contains(name)) { league.Items.Add(name); }
            }
        };
        timer.Start();
        status.Text = LootPrices.Status;
        this.Disposed += (_, _) => timer.Dispose();
        LootPrices.LoadLeagues();

        this.Controls.AddRange(new Control[] { enabled, leagueLabel, league, thresholdLabel, threshold, unit, uniques, watchLabel, watchName, watchAdd, watchList, watchRemove, status, hint });
    }
}
