namespace Poe2Map;

/// <summary>Tus secme kutusu: tikla, tusa bas (Ctrl / Alt / Shift ile de olur). Delete ya da Backspace tusu kaldirir.</summary>
internal sealed class HotKeyBox : TextBox
{
    private readonly Action<Keys> changed;

    internal HotKeyBox(Keys current, Action<Keys> changed)
    {
        this.changed = changed;
        this.ReadOnly = true;
        this.BackColor = SystemColors.Window;
        this.Cursor = Cursors.Hand;
        this.ShortcutsEnabled = false;
        this.Text = Describe(current);
    }

    internal static string Describe(Keys keys)
    {
        var key = keys & Keys.KeyCode;
        if (key == Keys.None) { return "none"; }

        var name = key is >= Keys.D0 and <= Keys.D9 ? ((char)('0' + (key - Keys.D0))).ToString() : key.ToString();
        if (keys.HasFlag(Keys.Shift)) { name = "Shift+" + name; }
        if (keys.HasFlag(Keys.Alt)) { name = "Alt+" + name; }
        if (keys.HasFlag(Keys.Control)) { name = "Ctrl+" + name; }
        return name;
    }

    protected override bool IsInputKey(Keys keyData) => true;

    protected override void OnKeyDown(KeyEventArgs e)
    {
        e.SuppressKeyPress = true;
        e.Handled = true;
        if (e.KeyCode is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin) { return; }

        var chosen = e.KeyCode is Keys.Delete or Keys.Back ? Keys.None : e.KeyData;
        this.changed(chosen);
        this.Text = Describe(chosen);
    }
}