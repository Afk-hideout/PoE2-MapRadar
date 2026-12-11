namespace Poe2Map;

/// <summary>
///     Tus secme kutusu: tikla, tusa bas (Ctrl / Alt / Shift ile de olur; F tuslari dahil butun tuslar). allowMouse
///     acikken farenin orta ve yan tuslari da secilebiliyor (Mouse3/4/5): imlec kutunun ustundeyken basmak yetiyor.
///     Delete ya da Backspace tusu kaldirir.
/// </summary>
internal sealed class HotKeyBox : TextBox
{
    private readonly Action<Keys> changed;
    private readonly bool allowMouse;

    internal HotKeyBox(Keys current, Action<Keys> changed, bool allowMouse = false)
    {
        this.changed = changed;
        this.allowMouse = allowMouse;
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

        var name = key switch
        {
            >= Keys.D0 and <= Keys.D9 => ((char)('0' + (key - Keys.D0))).ToString(),
            Keys.MButton => "Mouse3",
            Keys.XButton1 => "Mouse4",
            Keys.XButton2 => "Mouse5",
            _ => key.ToString(),
        };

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

        this.Choose(e.KeyCode is Keys.Delete or Keys.Back ? Keys.None : e.KeyData);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (!this.allowMouse) { return; }

        var button = e.Button switch
        {
            MouseButtons.Middle => Keys.MButton,
            MouseButtons.XButton1 => Keys.XButton1,
            MouseButtons.XButton2 => Keys.XButton2,
            _ => Keys.None,
        };

        if (button != Keys.None) { this.Choose(button | ModifierKeys); }
    }

    private void Choose(Keys chosen)
    {
        this.changed(chosen);
        this.Text = Describe(chosen);
    }
}
