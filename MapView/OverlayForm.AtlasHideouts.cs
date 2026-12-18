namespace Poe2Map;

/// <summary>
///     Player Hideout odulleri (18.12.2026, kullanici istegi: "hideout odullerini de okuyup ekrana yazdir").
///     Odul dugumun kendi verisinde (MapScan/AtlasHideout.cs), ustune gelmeden okunuyor. Yuklu her Player Hideout
///     dugumu 10 sn'de bir okunuyor; atlasta dugumun altina odul ve fiyati yaziliyor (Scarce turuncu, Common altin),
///     uyari kutusu ve ok etiketi "Player Hideout: 3x Divine Orb". Oduller dosyada (atlas-hideout-odul.txt): dugum
///     panelden cikinca da (uzak ok) biliniyor. Bitirilen ya da artik hideout olmayan hucrenin odulu siliniyor.
///     Ayarlar > Atlas listesi de satirin sonuna odulu yaziyor (MapOverlay/AtlasPage.cs, HideoutRewardText).
/// </summary>
internal sealed partial class OverlayForm
{
    private static readonly Color HideoutColor = Color.FromArgb(255, 205, 70);
    private static readonly Color HideoutScarceColor = Color.FromArgb(255, 145, 40);
    private static readonly TimeSpan HideoutRecheck = TimeSpan.FromSeconds(10);

    private readonly Dictionary<(int X, int Y), DateTime> hideoutChecked = new();
    private readonly HashSet<(int X, int Y)> hideoutUnread = new();
    private readonly object hideoutLoadLock = new();
    private volatile Dictionary<(int X, int Y), AtlasHideout.Reward> hideoutRewards = new();
    private volatile bool hideoutRewardsLoaded;

    private static string HideoutRewardsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "poe2-map", "atlas-hideout-odul.txt");

    /// <summary>Arka plan (RefreshAtlas, uyarilardan once): yuklu Player Hideout dugumlerinin odulu.</summary>
    private void RefreshHideoutRewards(IntPtr h, List<AtlasReader.Node> built)
    {
        this.EnsureHideoutRewards();
        var now = DateTime.UtcNow;
        var rewards = new Dictionary<(int X, int Y), AtlasHideout.Reward>(this.hideoutRewards);
        var changed = false;
        foreach (var n in built)
        {
            var cell = (n.X, n.Y);
            if (!AtlasHideout.IsHideout(n) || n.Completed || n.Failed)
            {
                changed |= rewards.Remove(cell);
                continue;
            }

            if (this.hideoutChecked.TryGetValue(cell, out var at) && now - at < HideoutRecheck) { continue; }
            this.hideoutChecked[cell] = now;
            if (AtlasHideout.Read(h, n.Element) is not { } reward)
            {
                if (this.hideoutUnread.Add(cell)) { CrashLog.Write($"player hideout odulu okunamadi ({n.X},{n.Y})", null); }
                continue;
            }

            if (rewards.TryGetValue(cell, out var old) && old == reward) { continue; }
            rewards[cell] = reward;
            changed = true;
        }

        if (!changed) { return; }
        this.hideoutRewards = rewards;
        SaveHideoutRewards(rewards);
        var text = string.Join("; ", rewards.OrderBy(r => r.Key).Select(r => $"({r.Key.X},{r.Key.Y}) {r.Value.Name}{(r.Value.Scarce ? " [scarce]" : "")}"));
        CrashLog.Write($"player hideout odulleri: {(text.Length == 0 ? "-" : text)}", null);
    }

    /// <summary>Ok ve uyari etiketi: "Player Hideout: 3x Divine Orb" (odul bilinmiyorsa yalniz ad).</summary>
    private string NodeLabel(AtlasReader.Node node) =>
        AtlasHideout.IsHideout(node) && this.hideoutRewards.TryGetValue((node.X, node.Y), out var r) ? $"{node.Name}: {r.Name}" : node.Name;

    /// <summary>Odul ve fiyati: "3x Divine Orb (3 div)"; bilinmiyorsa null. Ayarlar penceresi de cagiriyor.</summary>
    internal string? HideoutRewardText((int X, int Y) cell)
    {
        this.EnsureHideoutRewards();
        if (!this.hideoutRewards.TryGetValue(cell, out var reward)) { return null; }
        var style = this.lootStyle;
        return RuneshapePrice(reward.Name) is { } price
            ? $"{reward.Name} ({price * LootPrices.PerDivine(style.Unit):0.##} {UnitName(style.Unit)})"
            : reward.Name;
    }

    /// <summary>Odul ve fiyati dugumun altina.</summary>
    private void PaintHideoutReward(Graphics g, (int X, int Y) cell, PointF p, float top)
    {
        if (this.HideoutRewardText(cell) is not { } text) { return; }
        var scarce = this.hideoutRewards.TryGetValue(cell, out var reward) && reward.Scarce;
        DrawAtlasText(g, text, scarce ? HideoutScarceColor : HideoutColor, p.X, top);
    }

    /// <summary>Dosyadaki oduller bir kez (atlas okumasi da, ayarlar penceresi de ilk cagiran olabilir).</summary>
    private void EnsureHideoutRewards()
    {
        if (this.hideoutRewardsLoaded) { return; }
        lock (this.hideoutLoadLock)
        {
            if (this.hideoutRewardsLoaded) { return; }
            this.hideoutRewards = LoadHideoutRewards();
            this.hideoutRewardsLoaded = true;
        }
    }

    private static Dictionary<(int X, int Y), AtlasHideout.Reward> LoadHideoutRewards()
    {
        var rewards = new Dictionary<(int X, int Y), AtlasHideout.Reward>();
        try
        {
            if (!File.Exists(HideoutRewardsPath)) { return rewards; }
            foreach (var line in File.ReadAllLines(HideoutRewardsPath))
            {
                var parts = line.Split('\t');
                var xy = parts[0].Split(',');
                if (parts.Length < 3 || xy.Length != 2 || !int.TryParse(xy[0], out var x) || !int.TryParse(xy[1], out var y)) { continue; }
                rewards[(x, y)] = new AtlasHideout.Reward(parts[1], parts[2] == "1");
            }
        }
        catch (Exception ex)
        {
            CrashLog.Write("hideout odul dosyasi okunamadi", ex);
        }

        return rewards;
    }

    private static void SaveHideoutRewards(Dictionary<(int X, int Y), AtlasHideout.Reward> rewards)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(HideoutRewardsPath)!);
            File.WriteAllLines(HideoutRewardsPath, rewards.Select(r => $"{r.Key.X},{r.Key.Y}\t{r.Value.Name}\t{(r.Value.Scarce ? 1 : 0)}"));
        }
        catch (Exception ex)
        {
            CrashLog.Write("hideout odul dosyasi yazilamadi", ex);
        }
    }
}
