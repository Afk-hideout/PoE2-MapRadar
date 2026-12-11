namespace Poe2Map;

/// <summary>
///     Mechanics sekmesi: simge adi basina ac/kapat. Bilinen mekanikler varsayilan acik, digerleri kapali
///     (MechanicIcons.DefaultOn); kullanicinin secimi her zaman onceliklidir.
///
///         ikon-acik    = RitualRune
///         ikon-kapali  = ShrineActive
///         ikon-gorulen = Checkpoint        (gorulmus, secim yok: varsayilan gecerli)
/// </summary>
internal sealed partial class OverlaySettings
{
    private readonly object iconGate = new();
    private readonly SortedSet<string> seenIcons = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> iconChoice = new(StringComparer.Ordinal);

    internal List<string> SeenIcons { get { lock (this.iconGate) { return this.seenIcons.ToList(); } } }

    internal bool IconEnabled(string id)
    {
        lock (this.iconGate) { return this.iconChoice.TryGetValue(id, out var on) ? on : MechanicIcons.DefaultOn(id); }
    }

    internal void SetIcon(string id, bool on)
    {
        lock (this.iconGate) { this.iconChoice[id] = on; this.seenIcons.Add(id); }
    }

    internal bool RememberIcons(IEnumerable<string> ids)
    {
        var added = false;
        lock (this.iconGate) { foreach (var id in ids) { added |= this.seenIcons.Add(id); } }
        return added;
    }

    private static void ReadIconLine(OverlaySettings settings, string key, string value)
    {
        if (value.Length == 0 || key is not ("ikon-acik" or "ikon-kapali" or "ikon-gorulen")) { return; }

        lock (settings.iconGate)
        {
            settings.seenIcons.Add(value);
            if (key != "ikon-gorulen") { settings.iconChoice[value] = key == "ikon-acik"; }
        }
    }

    private IEnumerable<string> IconLines()
    {
        yield return "";
        yield return "# Lig mekanikleri (Mechanics sekmesi): simge adina gore ac/kapat";
        List<string> lines;
        lock (this.iconGate)
        {
            lines = this.seenIcons
                .Select(id => this.iconChoice.TryGetValue(id, out var on) ? $"{(on ? "ikon-acik" : "ikon-kapali")} = {id}" : $"ikon-gorulen = {id}")
                .ToList();
        }

        foreach (var line in lines) { yield return line; }
    }
}