namespace Poe2Map;

/// <summary>
///     Atlasta izlenen bir harita bulununca ekranin sag altinda cikan kutu, ornegin
///     "Player Hideout found - 2 maps away". Yalnizca carpiyla kapanir; acikken yeni bulunanlar alta eklenir.
///     Oyundan odak almasin diye etkinlestirilmeden gosteriliyor. En ustte olmasi TopMost ozelligiyle degil
///     CreateParams ile, cunku TopMost ozelligi gosterirken pencereyi etkinlestiriyor.
/// </summary>
internal sealed class AtlasAlertForm : Form
{
    private const int MaxLines = 12;
    private static readonly Font LineFont = new("Segoe UI", 10f, FontStyle.Bold);

    private readonly Label body = new() { AutoSize = false, Location = new Point(12, 10), Font = LineFont };
    private readonly List<string> lines = new();

    internal AtlasAlertForm()
    {
        this.Text = "Atlas alert";
        this.FormBorderStyle = FormBorderStyle.FixedToolWindow;
        this.ShowInTaskbar = false;
        this.StartPosition = FormStartPosition.Manual;
        this.Controls.Add(this.body);
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ExStyle |= 0x00000008; // WS_EX_TOPMOST
            return p;
        }
    }

    /// <summary>Yeni satirlari ekler; kutuyu boyutlandirip <paramref name="area"/> icinde sag alta koyar.</summary>
    internal void Add(IEnumerable<string> found, Rectangle area)
    {
        this.lines.AddRange(found);
        var shown = this.lines.Count <= MaxLines
            ? this.lines
            : this.lines.Skip(this.lines.Count - (MaxLines - 1)).Prepend($"(+{this.lines.Count - MaxLines + 1} earlier)").ToList();
        this.body.Text = string.Join(Environment.NewLine, shown);

        var text = TextRenderer.MeasureText(this.body.Text, LineFont);
        this.body.Size = new Size(Math.Max(260, text.Width + 8), text.Height + 4);
        this.ClientSize = new Size(this.body.Width + 24, this.body.Height + 20);
        this.Location = new Point(area.Right - this.Width - 12, area.Bottom - this.Height - 12);
    }
}
