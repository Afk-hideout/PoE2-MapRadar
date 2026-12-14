namespace Poe2Map;

/// <summary>
///     Atlas sekmesindeki uyari kutusu: virgulle ayrilmis harita adlari. Yazilmakta olan adin bas harflerine
///     uyan harita adlari (once adi o harflerle baslayanlar, sonra bir kelimesi o harflerle baslayanlar)
///     kutunun hemen altindaki listede cikar; tiklayinca ya da oklarla secip Enter'a basinca ad tamamlanir
///     ve kaydedilir. Her harfte degil, yazmayi biraktiktan 1 saniye sonra kaydediliyor: "P" yazildigi anda
///     adinda P gecen her harita icin uyari cikmasin, ama radar o arada kapanirsa da yazilan kaybolmasin.
///     Ayrica Enter, listeden secim, kutudan cikis (listeye tiklama haric) ve pencere kapanisi kaydediyor.
/// </summary>
internal static class AtlasAlertInput
{
    private const int MaxSuggestions = 40;

    /// <summary>Denetimleri <paramref name="parent"/>'a ekler; pencere kapanirken cagrilacak kaydi doner.</summary>
    internal static Action Attach(Control parent, OverlaySettings settings, OverlayForm overlay, Action apply, int x, int y, int width)
    {
        var label = new Label
        {
            Text = "Popup when these maps appear (comma separated)",
            AutoSize = true,
            Location = new Point(x, y),
        };
        var box = new TextBox { Text = settings.AtlasAlerts };
        box.SetBounds(x, y + 20, width, 24);
        var list = new ListBox { IntegralHeight = false, Visible = false, TabStop = false };
        list.SetBounds(x, y + 46, width, 84);
        parent.Controls.AddRange(new Control[] { label, box, list });

        // Kayit kutunun kendisinden degil bu kopyadan: pencere kapanirken kutunun tutamaci yok ediliyor ve
        // box.Text, pencere acildigindaki ilk yaziyi donduruyor. 14.12.2026 03:56: "Untainted Paradise, Castaway,
        // Player Hideout" yazildi, pencere kapaninca kutudaki eski (bos) yazi kaydedildi ve adlar silindi.
        var current = settings.AtlasAlerts;

        void Save()
        {
            var text = current.Trim().TrimEnd(',').Trim();
            if (text == settings.AtlasAlerts) { return; }
            settings.AtlasAlerts = text;
            apply();
            settings.Save();
        }

        // son virgulden sonraki, yazilmakta olan adin basladigi yer
        int WordStart()
        {
            var text = box.Text;
            var start = text.LastIndexOf(',') + 1;
            while (start < text.Length && text[start] == ' ') { start++; }
            return start;
        }

        void Suggest()
        {
            var word = box.Text[WordStart()..].Trim();
            if (word.Length == 0) { list.Visible = false; return; }

            var parts = box.Text.Split(',');
            var others = parts.Take(parts.Length - 1).Select(p => p.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var matches = overlay.Atlas.All()
                .Select(n => n.Name)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(n => !others.Contains(n))
                .Select(n => (n, rank: n.StartsWith(word, StringComparison.OrdinalIgnoreCase) ? 0
                    : n.Split(' ').Any(w => w.StartsWith(word, StringComparison.OrdinalIgnoreCase)) ? 1 : 2))
                .Where(t => t.rank < 2)
                .OrderBy(t => t.rank)
                .ThenBy(t => t.n, StringComparer.OrdinalIgnoreCase)
                .Take(MaxSuggestions)
                .Select(t => (object)t.n)
                .ToArray();

            list.BeginUpdate();
            list.Items.Clear();
            list.Items.AddRange(matches);
            list.EndUpdate();
            list.Visible = matches.Length > 0;
            if (list.Visible) { list.BringToFront(); }
        }

        void Pick()
        {
            if (list.SelectedItem is not string name) { return; }
            box.Text = box.Text[..WordStart()] + name; // TextChanged listeyi yeniden acar, hemen ardindan kapaniyor
            box.SelectionStart = box.Text.Length;
            list.Visible = false;
            Save();
            box.Focus();
        }

        var idle = new System.Windows.Forms.Timer { Interval = 1000 };
        idle.Tick += (_, _) =>
        {
            idle.Stop();
            Save();
        };
        parent.Disposed += (_, _) => idle.Dispose();
        box.TextChanged += (_, _) =>
        {
            if (!box.IsHandleCreated || box.IsDisposed) { return; }
            current = box.Text;
            Suggest();
            idle.Stop();
            idle.Start();
        };
        box.KeyDown += (_, e) =>
        {
            if (list.Visible && e.KeyCode is Keys.Down or Keys.Up)
            {
                var next = list.SelectedIndex + (e.KeyCode == Keys.Down ? 1 : -1);
                list.SelectedIndex = Math.Clamp(next, 0, list.Items.Count - 1);
                e.SuppressKeyPress = true;
            }
            else if (e.KeyCode == Keys.Escape && list.Visible)
            {
                list.Visible = false;
                e.SuppressKeyPress = true;
            }
            else if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                if (list.Visible && list.SelectedIndex >= 0) { Pick(); }
                else { list.Visible = false; Save(); }
            }
        };
        list.Click += (_, _) => Pick();

        // Listeye tiklamak da kutudan cikis sayiliyor: odak yerlestikten sonra bak, liste aldiysa kaydetme.
        // Pencere kapanirken de Leave geliyor: o durumda AtlasPage.Dispose'daki kayit yeter.
        box.Leave += (_, _) =>
        {
            if (!parent.IsHandleCreated || parent.IsDisposed) { return; }
            try
            {
                parent.BeginInvoke(new Action(() =>
                {
                    if (parent.IsDisposed || list.Focused) { return; }
                    list.Visible = false;
                    Save();
                }));
            }
            catch (InvalidOperationException)
            {
            }
        };

        return Save;
    }
}
