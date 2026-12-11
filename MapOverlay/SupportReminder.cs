namespace Poe2Map;

/// <summary>
///     Ekranin sag altinda kucuk destek kutusu: program her acilista ve tepsiden "Exit" ile her kapatilista.
///     Carpiyla ya da Close ile kapanir, bir sure sonra kendiliginden kapanir. Kalici kapatma secenegi
///     bilerek yok. Guncelleme icin yapilan cikista gosterilmez.
/// </summary>
internal sealed class SupportReminder : Form
{
    private const int StartSeconds = 30;
    private const int ExitSeconds = 20;

    private readonly Button close = new() { FlatStyle = FlatStyle.System };
    private readonly System.Windows.Forms.Timer countdown = new() { Interval = 1000 };
    private int secondsLeft;

    /// <summary>Kutuyu gosterir; kapaninca <paramref name="closed"/> cagrilir.</summary>
    internal static void Show(bool exiting, Action? closed)
    {
        var form = new SupportReminder(exiting);
        form.FormClosed += (_, _) => closed?.Invoke();
        form.Show();
    }

    private SupportReminder(bool exiting)
    {
        this.Text = "AFK Hideout";
        this.FormBorderStyle = FormBorderStyle.FixedToolWindow;
        this.ShowInTaskbar = false;
        this.TopMost = true;
        this.StartPosition = FormStartPosition.Manual;
        this.ClientSize = new Size(380, 126);

        var title = new Label
        {
            Text = exiting ? "Thanks for using AFK Hideout!" : "Welcome to AFK Hideout!",
            Font = new Font(this.Font.FontFamily, 11f, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(14, 12),
        };

        var body = new Label
        {
            Text = "AFK Hideout is free. If it helps you, you can support its updates on Patreon.",
            AutoSize = false,
            Location = new Point(14, 40),
            Size = new Size(352, 36),
        };

        var support = new Button
        {
            Text = "Support on Patreon",
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(255, 66, 77),
            ForeColor = Color.White,
            Cursor = Cursors.Hand,
            Location = new Point(14, 84),
            Size = new Size(170, 30),
        };
        support.FlatAppearance.BorderSize = 0;
        support.Click += (_, _) =>
        {
            SupportLink.Open();
            this.Close();
        };

        this.close.Location = new Point(276, 84);
        this.close.Size = new Size(90, 30);
        this.close.Click += (_, _) => this.Close();

        this.Controls.AddRange(new Control[] { title, body, support, this.close });

        var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);
        this.Location = new Point(area.Right - this.Width - 12, area.Bottom - this.Height - 12);

        this.secondsLeft = exiting ? ExitSeconds : StartSeconds;
        this.UpdateCloseText();
        this.countdown.Tick += (_, _) =>
        {
            this.secondsLeft--;
            if (this.secondsLeft <= 0) { this.Close(); }
            else { this.UpdateCloseText(); }
        };
        this.countdown.Start();
        this.FormClosed += (_, _) => this.countdown.Dispose();
    }

    private void UpdateCloseText() => this.close.Text = $"Close ({this.secondsLeft})";
}
