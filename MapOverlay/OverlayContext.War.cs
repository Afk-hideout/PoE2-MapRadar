namespace Poe2Map;

/// <summary>
///     Kale savasi: tepsi menusunden "Castle war" penceresi ve arka planda 5 dakikada bir API kontrolu. Ayarlarda
///     hesap yaziliysa (lig-hesap) o hesabin kalesi el degistirince, saldiri altina girince ya da Blood Moon gelince
///     sag altta uyari kutusu cikar. Hesap bos ise hic istek atilmiyor.
/// </summary>
internal sealed partial class OverlayContext
{
    private readonly System.Windows.Forms.Timer warTimer = new() { Interval = 5 * 60 * 1000 };
    private CastleWarWindow? warWindow;
    private CastleWarFeed.Snapshot? warLast;
    private AtlasAlertForm? warAlert;
    private bool warChecking;

    private void StartWarWatch()
    {
        this.warTimer.Tick += (_, _) => this.CheckWar();
        this.warTimer.Start();
        this.CheckWar();
    }

    private void OpenWar()
    {
        if (this.warWindow is null || this.warWindow.IsDisposed) { this.warWindow = new CastleWarWindow(this.settings); }
        this.warWindow.Show();
        this.warWindow.Activate();
    }

    private async void CheckWar()
    {
        var account = this.settings.WarAccount.Trim();
        if (account.Length == 0 || this.warChecking) { return; }
        this.warChecking = true;
        try
        {
            var now = await CastleWarFeed.FetchAsync(this.settings.LootLeague);
            if (now is null) { return; }
            if (this.warLast is { } before && before.League == now.League)
            {
                var lines = CastleWarFeed.AccountChanges(before, now, account);
                if (lines.Count > 0)
                {
                    CrashLog.Write($"kale savasi uyarisi: {string.Join("; ", lines)}", null);
                    if (this.warAlert is null || this.warAlert.IsDisposed) { this.warAlert = new AtlasAlertForm { Text = "Castle war" }; }
                    this.warAlert.Add(lines, Screen.FromControl(this.overlay).WorkingArea);
                    if (!this.warAlert.Visible) { this.warAlert.Show(); }
                }
            }

            this.warLast = now;
        }
        finally
        {
            this.warChecking = false;
        }
    }
}
