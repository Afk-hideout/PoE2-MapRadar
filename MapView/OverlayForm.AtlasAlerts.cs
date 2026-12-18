namespace Poe2Map;

/// <summary>
///     Atlasta izlenen haritalar: adi ayarlardaki adlardan birini iceren bir harita atlas okunurken ilk kez
///     goruldugunde ekranda uyari kutusu cikar (AtlasAlertForm). Her harita (hucre + kimlik) bir kez:
///     bulunanlar dosyada tutuluyor, program yeniden acilinca ayni harita icin tekrar cikmiyor.
///     Bitirilen ve basarisiz olunan haritalar sayilmiyor.
/// </summary>
internal sealed partial class OverlayForm
{
    private const int AlertedKeep = 5000;

    private string[] alertNames = Array.Empty<string>();
    private readonly List<string> alertedOrder = new();
    private readonly HashSet<string> alerted = new();
    private bool alertedLoaded;
    private AtlasAlertForm? alertForm;

    private static string AlertedPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "poe2-map", "atlas-uyari-bulunan.txt");

    /// <summary>Virgulle ayrilmis adlar. 3 harften kisa olanlar yok sayiliyor (her haritaya uymasin diye).</summary>
    internal void SetAtlasAlerts(string text)
    {
        var names = text.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(n => n.Length >= 3)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var old = Volatile.Read(ref this.alertNames);
        Volatile.Write(ref this.alertNames, names);
        if (!old.SequenceEqual(names, StringComparer.OrdinalIgnoreCase))
        {
            CrashLog.Write($"atlas uyari adlari: {(names.Length == 0 ? "-" : string.Join(", ", names))}", null);
        }
    }

    /// <summary>Atlas her okundugunda, zamanlayici izleginde (RefreshAtlas tek seferde bir kez calisiyor).</summary>
    private void CheckAtlasAlerts(List<AtlasReader.Node> built, Dictionary<(int, int), (int, int)> tree)
    {
        var names = Volatile.Read(ref this.alertNames);
        if (names.Length == 0) { return; }
        if (!this.alertedLoaded) { this.LoadAlerted(); }

        var lines = new List<string>();
        foreach (var n in built)
        {
            if (n.Completed || n.Failed) { continue; }
            if (!AlertMatch(n.Name, names)) { continue; }

            var key = $"{n.X},{n.Y},{n.Id}";
            if (!this.alerted.Add(key)) { continue; }
            this.alertedOrder.Add(key);

            var route = AtlasModel.Route(tree, (n.X, n.Y));
            var how = route.Count switch
            {
                0 => "route not known yet",
                1 => "can be entered now",
                _ => $"{route.Count - 1} maps away",
            };
            lines.Add($"{this.NodeLabel(n)} found - {how}");
        }

        if (lines.Count == 0) { return; }

        this.SaveAlerted();
        CrashLog.Write("atlas uyarisi: " + string.Join("; ", lines), null);
        try { this.BeginInvoke(new Action(() => this.ShowAtlasAlert(lines))); }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException) { }
    }

    /// <summary>Harita adi uyari adlarindan birini iceriyor mu (atlas cizimi her karede cagiriyor: LINQ yok).</summary>
    private static bool AlertMatch(string name, string[] names)
    {
        foreach (var x in names)
        {
            if (name.Contains(x, StringComparison.OrdinalIgnoreCase)) { return true; }
        }

        return false;
    }

    private void ShowAtlasAlert(List<string> lines)
    {
        if (this.alertForm is null || this.alertForm.IsDisposed) { this.alertForm = new AtlasAlertForm(); }
        this.alertForm.Add(lines, Screen.FromControl(this).WorkingArea);
        if (!this.alertForm.Visible) { this.alertForm.Show(); }
    }

    private void LoadAlerted()
    {
        this.alertedLoaded = true;
        try
        {
            if (!File.Exists(AlertedPath)) { return; }
            foreach (var line in File.ReadAllLines(AlertedPath))
            {
                var key = line.Trim();
                if (key.Length > 0 && this.alerted.Add(key)) { this.alertedOrder.Add(key); }
            }
        }
        catch (Exception ex)
        {
            CrashLog.Write("atlas uyari dosyasi okunamadi", ex);
        }
    }

    private void SaveAlerted()
    {
        try
        {
            if (this.alertedOrder.Count > AlertedKeep)
            {
                var drop = this.alertedOrder.Count - AlertedKeep;
                foreach (var old in this.alertedOrder.Take(drop)) { this.alerted.Remove(old); }
                this.alertedOrder.RemoveRange(0, drop);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(AlertedPath)!);
            File.WriteAllLines(AlertedPath, this.alertedOrder);
        }
        catch (Exception ex)
        {
            CrashLog.Write("atlas uyari dosyasi yazilamadi", ex);
        }
    }
}
