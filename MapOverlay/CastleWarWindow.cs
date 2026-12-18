namespace Poe2Map;

/// <summary>
///     Tepsi menusu > "Castle war": API'deki savas haritasi (99 kale) kendi cizimimizle. Renk faction, boyut kalenin
///     gucu, kirmizi cizgi iki faction arasindaki sinir. Secilen faction'a komsu en zayif dusman kaleleri kirmizi halka
///     ve sira numarasiyla isaretli, sagda liste. Kendi hesabinin kaleleri beyaz halka. Acikken 5 dakikada bir
///     yenilenir. Metinler Ingilizce (oyunla birlikte gorunuyor).
/// </summary>
internal sealed class CastleWarWindow : Form
{
    private const int MaxTargets = 12;
    private static readonly Font ListFont = new("Consolas", 9f);
    private static readonly Font RankFont = new("Segoe UI", 8f, FontStyle.Bold);

    private readonly OverlaySettings settings;
    private readonly Canvas map = new() { Location = new Point(10, 44), Size = new Size(720, 440), BackColor = Color.FromArgb(22, 22, 28) };
    private readonly ComboBox faction = new() { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(92, 10), Width = 100 };
    private readonly TextBox account = new() { Location = new Point(300, 10), Width = 150, PlaceholderText = "Name#1234" };
    private readonly Button refresh = new() { Text = "Refresh", Location = new Point(460, 9), Width = 80 };
    private readonly Label status = new() { AutoSize = false, Location = new Point(550, 13), Size = new Size(530, 20) };
    private readonly Label list = new() { AutoSize = false, Location = new Point(742, 44), Size = new Size(340, 440), Font = ListFont };
    private readonly ToolTip tip = new() { InitialDelay = 100, ReshowDelay = 50, AutoPopDelay = 20000 };
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 5 * 60 * 1000 };
    private CastleWarFeed.Snapshot? data;
    private List<CastleWarFeed.Target> targets = new();
    private int hovered = -1;
    private bool loading;

    internal CastleWarWindow(OverlaySettings settings)
    {
        this.settings = settings;
        this.Text = "Castle war - Conquerors of Wraeclast";
        this.FormBorderStyle = FormBorderStyle.FixedSingle;
        this.MaximizeBox = false;
        this.StartPosition = FormStartPosition.CenterScreen;
        this.ClientSize = new Size(1092, 494);

        this.faction.Items.AddRange(CastleWarFeed.Factions);
        this.faction.SelectedItem = settings.WarFaction;
        this.account.Text = settings.WarAccount;
        this.Controls.AddRange(new Control[]
        {
            new Label { Text = "Your faction:", AutoSize = true, Location = new Point(10, 13) }, this.faction,
            new Label { Text = "Account:", AutoSize = true, Location = new Point(240, 13) }, this.account,
            this.refresh, this.status, this.map, this.list,
        });
        this.tip.SetToolTip(this.account, "Your castles are ringed white and you get a popup when one is lost. Stays on this PC.");

        this.faction.SelectedIndexChanged += (_, _) =>
        {
            this.settings.WarFaction = this.faction.SelectedItem as string ?? "Karui";
            this.settings.Save();
            this.Recompute();
        };
        this.account.Leave += (_, _) => this.SaveAccount();
        this.account.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { this.SaveAccount(); e.SuppressKeyPress = true; } };
        this.refresh.Click += (_, _) => this.Reload();
        this.map.Paint += (_, e) => this.PaintMap(e.Graphics);
        this.map.MouseMove += (_, e) => this.Hover(e.Location);
        this.timer.Tick += (_, _) => this.Reload();
        this.Shown += (_, _) => { this.Reload(); this.timer.Start(); };
        this.FormClosed += (_, _) => this.timer.Dispose();
    }

    private static Color FactionColor(string faction) => faction switch
    {
        "Ezomyte" => Color.FromArgb(90, 150, 255),
        "Maraketh" => Color.FromArgb(240, 190, 70),
        "Karui" => Color.FromArgb(80, 220, 140),
        _ => Color.FromArgb(150, 150, 150),
    };

    private static float Radius(CastleWarFeed.Castle c) => 3f + (float)(6 * c.Strength);

    private void SaveAccount()
    {
        if (this.settings.WarAccount == this.account.Text.Trim()) { return; }
        this.settings.WarAccount = this.account.Text.Trim();
        this.settings.Save();
        this.Recompute();
    }

    private async void Reload()
    {
        if (this.loading) { return; }
        this.loading = true;
        this.status.Text = "Loading...";
        var snap = await CastleWarFeed.FetchAsync(this.settings.LootLeague);
        this.loading = false;
        if (this.IsDisposed) { return; }
        if (snap is null)
        {
            this.status.Text = "Could not load the castle data; trying again in 5 minutes.";
            return;
        }

        this.data = snap;
        var counts = string.Join(" | ", CastleWarFeed.Factions.Select(f => $"{f} {snap.Count(f)}"));
        var when = snap.Updated is { } u ? $"  (updated {u.ToLocalTime():HH:mm})" : "";
        this.status.Text = $"{snap.League}: {counts}{when}";
        this.Recompute();
        CrashLog.Write($"kale savasi penceresi: {counts}{when}, hedef ilk 3: {string.Join(", ", this.targets.Take(3).Select(t => $"#{t.Castle.Index} {t.Castle.Faction} %{t.Castle.Strength * 100:0}"))}", null);
    }

    private void Recompute()
    {
        var snap = this.data;
        if (snap is null) { return; }
        var mine = this.settings.WarFaction;
        this.targets = CastleWarFeed.Targets(snap, mine);

        var lines = new List<string>
        {
            $"Targets for {mine}",
            $"(enemy castles next to {mine}, weakest first)",
            "",
            " #  castle  faction   str  cmd  next",
        };
        lines.AddRange(this.targets.Take(MaxTargets).Select((t, i) =>
            $"{i + 1,2}  #{t.Castle.Index,-5} {t.Castle.Faction,-9}{t.Castle.Strength * 100,3:0}% {t.Castle.Commanders,4}  {t.Friendly}"));
        if (this.targets.Count == 0) { lines.Add($"none: no enemy castle borders {mine}"); }

        var account = this.settings.WarAccount;
        if (account.Length > 0)
        {
            var own = snap.Castles.Where(c => CastleWarFeed.IsMine(c.Account, account)).ToList();
            lines.Add("");
            lines.Add($"Your castles: {own.Count}");
            lines.AddRange(own.Select(c => $"  #{c.Index,-5} str {c.Strength * 100,3:0}%  cmd {c.Commanders}{(c.UnderAttack ? "  UNDER ATTACK" : "")}{(c.BloodMoon ? "  BLOOD MOON" : "")}"));
        }

        lines.Add("");
        lines.Add("str = castle strength, cmd = commanders,");
        lines.Add($"next = {mine} castles next to it.");
        lines.Add("Hover a castle on the map for details.");
        this.list.Text = string.Join(Environment.NewLine, lines);
        this.map.Invalidate();
    }

    /// <summary>Izgaradan ekrana: y yukari, harita kutuya ortalanir.</summary>
    private (int MinX, int MaxY, float Scale, float Left, float Top) MapLayout()
    {
        var castles = this.data?.Castles ?? new List<CastleWarFeed.Castle>();
        int minX = castles.Count > 0 ? castles.Min(c => c.X) : -22, maxX = castles.Count > 0 ? castles.Max(c => c.X) : 21;
        int minY = castles.Count > 0 ? castles.Min(c => c.Y) : 0, maxY = castles.Count > 0 ? castles.Max(c => c.Y) : 21;
        var usable = new SizeF(this.map.Width - 20, this.map.Height - 40);
        var scale = Math.Min(usable.Width / (maxX - minX + 1), usable.Height / (maxY - minY + 1));
        var left = 10 + (usable.Width - scale * (maxX - minX + 1)) / 2;
        var top = 10 + (usable.Height - scale * (maxY - minY + 1)) / 2;
        return (minX, maxY, scale, left, top);
    }

    private PointF MapPoint((int MinX, int MaxY, float Scale, float Left, float Top) l, CastleWarFeed.Castle c) =>
        new(l.Left + (c.X - l.MinX + 0.5f) * l.Scale, l.Top + (l.MaxY - c.Y + 0.5f) * l.Scale);

    private void PaintMap(Graphics g)
    {
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var snap = this.data;
        if (snap is null)
        {
            TextRenderer.DrawText(g, this.loading ? "Loading..." : "No data yet", this.Font, new Point(20, 20), Color.Gainsboro);
            return;
        }

        var l = this.MapLayout();
        using (var front = new Pen(Color.FromArgb(150, 210, 70, 70), 1.6f))
        using (var same = new Pen(Color.FromArgb(70, 170, 170, 170), 1f))
        {
            foreach (var c in snap.Castles)
            {
                foreach (var i in c.Adjacent.Where(i => i > c.Index))
                {
                    if (!snap.ByIndex.TryGetValue(i, out var n)) { continue; }
                    g.DrawLine(n.Faction == c.Faction ? same : front, this.MapPoint(l, c), this.MapPoint(l, n));
                }
            }
        }

        var rank = this.targets.Take(MaxTargets).Select((t, i) => (t.Castle.Index, i + 1)).ToDictionary(x => x.Index, x => x.Item2);
        foreach (var c in snap.Castles)
        {
            var p = this.MapPoint(l, c);
            var r = Radius(c);
            using (var fill = new SolidBrush(FactionColor(c.Faction))) { g.FillEllipse(fill, p.X - r, p.Y - r, 2 * r, 2 * r); }
            if (c.BloodMoon) { Ring(g, Color.FromArgb(170, 20, 30), 2.5f, p, r + 6); }
            if (c.UnderAttack) { Ring(g, Color.OrangeRed, 2f, p, r + 8); }
            if (CastleWarFeed.IsMine(c.Account, this.settings.WarAccount)) { Ring(g, Color.White, 2f, p, r + 3); }
            if (rank.TryGetValue(c.Index, out var n))
            {
                Ring(g, Color.FromArgb(255, 70, 70), 2f, p, r + 3);
                var text = n.ToString();
                TextRenderer.DrawText(g, text, RankFont, new Point((int)(p.X + r + 2), (int)(p.Y - r - 12)), Color.White);
            }

            if (c.Index == this.hovered) { Ring(g, Color.Yellow, 1.5f, p, r + 5); }
        }

        var legend = "colour = faction   size = strength   red line = border between factions   red ring = target   white ring = yours";
        TextRenderer.DrawText(g, legend, this.Font, new Point(10, this.map.Height - 22), Color.Silver);
    }

    private static void Ring(Graphics g, Color color, float width, PointF p, float r)
    {
        using var pen = new Pen(color, width);
        g.DrawEllipse(pen, p.X - r, p.Y - r, 2 * r, 2 * r);
    }

    private void Hover(Point at)
    {
        var snap = this.data;
        if (snap is null) { return; }
        var l = this.MapLayout();
        var best = snap.Castles
            .Select(c => (Castle: c, Distance: Math.Sqrt(Math.Pow(this.MapPoint(l, c).X - at.X, 2) + Math.Pow(this.MapPoint(l, c).Y - at.Y, 2))))
            .Where(x => x.Distance <= Radius(x.Castle) + 6)
            .OrderBy(x => x.Distance)
            .Select(x => x.Castle)
            .FirstOrDefault();
        var index = best?.Index ?? -1;
        if (index == this.hovered) { return; }
        this.hovered = index;
        this.map.Invalidate();
        if (best is null) { this.tip.SetToolTip(this.map, null); return; }

        var held = best.Captured is { } since ? DateTime.UtcNow - since.ToUniversalTime() : (TimeSpan?)null;
        var heldText = held is { } h ? (h.TotalHours >= 24 ? $"{h.TotalDays:0.#} days" : $"{h.TotalHours:0.#} hours") : "?";
        var flags = (best.UnderAttack ? "  UNDER ATTACK" : "") + (best.BloodMoon ? "  BLOOD MOON" : "");
        var near = string.Join(", ", best.Adjacent.Where(snap.ByIndex.ContainsKey).Select(i => $"#{i} {snap.ByIndex[i].Faction}"));
        this.tip.SetToolTip(this.map,
            $"Castle #{best.Index}  ({best.X}, {best.Y}){flags}\n{best.Faction} - {(best.Account.Length > 0 ? best.Account : "?")}\n" +
            $"Strength {best.Strength * 100:0}%   Commanders {best.Commanders}\nHeld for {heldText}\nNext to: {near}");
    }

    private sealed class Canvas : Panel
    {
        internal Canvas()
        {
            this.DoubleBuffered = true;
            this.ResizeRedraw = true;
        }
    }
}
