namespace Poe2Map;

/// <summary>
///     Ayar penceresinin "Mechanics" sekmesi: haritada gorulen simgelerin listesi. Isaretli olan haritada belirgin
///     cizilir (Ritual, Breach, Essence, Strongbox, Shrine... varsayilan acik). Ustteki arama kutusu listeyi suzer.
///     Liste pencere acilirken dolduruluyor; oyunda yeni bir simge gorulurse bir sonraki acilista gelir.
/// </summary>
internal sealed class MechanicsPanel : Panel
{
    private sealed record Row(string Id)
    {
        public override string ToString() => this.Id == MechanicIcons.Label(this.Id) ? this.Id : $"{MechanicIcons.Label(this.Id)}  ({this.Id})";
    }

    private readonly OverlaySettings settings;
    private readonly CheckedListBox list;
    private bool filling;

    internal MechanicsPanel(OverlaySettings settings, Action apply)
    {
        this.settings = settings;

        var label = new Label
        {
            Location = new Point(12, 12),
            Size = new Size(456, 52),
            Text = "League mechanics on the map: tick an icon to show it as a coloured marker with its name. " +
                   "Known mechanics are on by default; walk around a map and new icons appear here.",
        };

        var searchLabel = new Label { Location = new Point(12, 71), Size = new Size(52, 20), Text = "Search:" };
        var search = new TextBox { Location = new Point(66, 68), Size = new Size(402, 23) };

        this.list = new CheckedListBox { Location = new Point(12, 98), Size = new Size(456, 330), CheckOnClick = true, IntegralHeight = false };
        this.list.ItemCheck += (_, e) =>
        {
            if (this.filling) { return; }
            settings.SetIcon(((Row)this.list.Items[e.Index]).Id, e.NewValue == CheckState.Checked);
            apply();
        };

        search.TextChanged += (_, _) => this.Fill(search.Text);
        this.Fill("");

        var allOn = new Button { Location = new Point(12, 436), Size = new Size(108, 28), Text = "All on" };
        allOn.Click += (_, _) => this.SetAll(true);
        var allOff = new Button { Location = new Point(128, 436), Size = new Size(108, 28), Text = "All off" };
        allOff.Click += (_, _) => this.SetAll(false);

        this.Controls.AddRange(new Control[] { label, searchLabel, search, this.list, allOn, allOff });
    }

    private void Fill(string filter)
    {
        filter = filter.Trim();
        this.filling = true;
        this.list.BeginUpdate();
        try
        {
            this.list.Items.Clear();
            foreach (var id in this.settings.SeenIcons.OrderBy(i => !MechanicIcons.DefaultOn(i)).ThenBy(i => MechanicIcons.Label(i)).ThenBy(i => i))
            {
                var row = new Row(id);
                if (filter.Length > 0 && !row.ToString().Contains(filter, StringComparison.OrdinalIgnoreCase)) { continue; }
                this.list.Items.Add(row, this.settings.IconEnabled(id));
            }
        }
        finally
        {
            this.list.EndUpdate();
            this.filling = false;
        }
    }

    private void SetAll(bool on)
    {
        for (var i = 0; i < this.list.Items.Count; i++) { this.list.SetItemChecked(i, on); }
    }
}