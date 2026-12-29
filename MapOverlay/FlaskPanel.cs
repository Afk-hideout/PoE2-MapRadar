namespace Poe2Map;

/// <summary>
///     Flasks sekmesi (AutoKeys.cs): can ya da energy shield esigin altina inince basilacak tus. "Now" satiri
///     okunan degerlerin oyundakiyle ayni oldugu gorulsun diye yarim saniyede bir yenileniyor.
/// </summary>
internal sealed class FlaskPanel : Panel
{
    internal FlaskPanel(OverlaySettings settings)
    {
        AddRow(this, "Life below", 16, settings.AutoLife);
        AddRow(this, "Energy shield below", 52, settings.AutoEs);

        var now = new Label { AutoSize = false, Font = new Font(this.Font, FontStyle.Bold) };
        now.SetBounds(16, 96, 520, 22);
        this.Controls.Add(now);

        var hint = new Label { AutoSize = false, ForeColor = SystemColors.GrayText };
        hint.SetBounds(16, 128, 520, 130);
        hint.Text = "The key is pressed only while the game window is in front and you are alive, at most once per " +
                    "\"wait\" for each row. Click a key box, then press the key (Delete = no key).\n\n" +
                    "It cannot tell whether the chat box is open: the key would be typed there.\n\n" +
                    "Off by default. Pressing keys for you may be against the game's Terms of Service and can put your account at risk.";
        this.Controls.Add(hint);

        var timer = new System.Windows.Forms.Timer { Interval = 500 };
        timer.Tick += (_, _) => now.Text = Describe(AutoKeys.Last);
        timer.Start();
        now.Text = Describe(AutoKeys.Last);
        this.Disposed += (_, _) => timer.Dispose();
    }

    private static string Describe(PlayerVitals.Vitals? vitals) => vitals is { } v
        ? $"Now: Life {v.Life} ({v.Life.Percent}%)   Mana {v.Mana}" +
          (v.Es.Percent is { } es ? $"   Energy shield {v.Es} ({es}%)" : "")
        : "Now: not in game (or the character is not found yet)";

    private static void AddRow(Panel panel, string text, int top, OverlaySettings.AutoKeyRule rule)
    {
        var enabled = new CheckBox { Text = text, Checked = rule.Enabled, AutoSize = false };
        enabled.SetBounds(16, top, 150, 24);
        enabled.CheckedChanged += (_, _) => rule.Enabled = enabled.Checked;

        var percent = new NumericUpDown { Minimum = 1, Maximum = 99, Value = Math.Clamp(rule.Percent, 1, 99) };
        percent.SetBounds(170, top + 1, 52, 24);
        percent.ValueChanged += (_, _) => rule.Percent = (int)percent.Value;

        var percentLabel = new Label { Text = "%   key", AutoSize = true };
        percentLabel.SetBounds(226, top + 4, 50, 20);

        var key = new HotKeyBox(rule.Key, k => rule.Key = k);
        key.SetBounds(280, top, 90, 24);

        var waitLabel = new Label { Text = "wait", AutoSize = true };
        waitLabel.SetBounds(380, top + 4, 34, 20);

        var wait = new NumericUpDown { Minimum = 100, Maximum = 60_000, Increment = 100, Value = Math.Clamp(rule.WaitMs, 100, 60_000) };
        wait.SetBounds(416, top + 1, 70, 24);
        wait.ValueChanged += (_, _) => rule.WaitMs = (int)wait.Value;

        var msLabel = new Label { Text = "ms", AutoSize = true };
        msLabel.SetBounds(490, top + 4, 30, 20);

        panel.Controls.AddRange(new Control[] { enabled, percent, percentLabel, key, waitLabel, wait, msLabel });
    }
}