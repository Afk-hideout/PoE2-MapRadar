using System.Text;
using System.Text.RegularExpressions;

namespace Poe2Map;

/// <summary>
///     Haritadaki lig mekanikleri: varligin MinimapIcon bileseninden simge adi okunur. PoE1'deki olcumle ayni yerler,
///     PoE2'de 06.12.2026 canli dogrulandi: bilesen +0x20 -> satir, satir +0x00 -> UTF-16 kimlik ("RitualRune",
///     "Essence", "Breach", "Strongbox", "ShrineActive"...), bilesen +0x3C = gizli (1). Ad varlik basina sabit degil
///     (Checkpoint -> CheckpointNotActive), bu yuzden her turda yeniden okunuyor.
/// </summary>
internal static class MechanicIcons
{
    internal readonly record struct Kind(Regex Pattern, string Label, int Rgb);

    /// <summary>Bilinen mekanikler: varsayilan olarak acik, rengi ve gorunen adi burada.</summary>
    internal static readonly Kind[] Kinds =
    {
        new(new Regex("^UniqueCorruptionVaalStrongbox|VaalStrongbox", RegexOptions.IgnoreCase), "Vaal Strongbox", 0xFF3CFF),
        new(new Regex("Strongbox", RegexOptions.IgnoreCase), "Strongbox", 0xFF961E),
        new(new Regex("^Breach", RegexOptions.IgnoreCase), "Breach", 0xB464FF),
        new(new Regex("^Essence", RegexOptions.IgnoreCase), "Essence", 0x00E6E6),
        new(new Regex("^Ritual", RegexOptions.IgnoreCase), "Ritual", 0xFF3C64),
        new(new Regex("^Shrine", RegexOptions.IgnoreCase), "Shrine", 0xFFE63C),
        new(new Regex("Delirium|Mirror", RegexOptions.IgnoreCase), "Delirium", 0xF0F0F0),
        new(new Regex("Expedition|Remnant", RegexOptions.IgnoreCase), "Expedition", 0x78C8FF),
        new(new Regex("Abyss", RegexOptions.IgnoreCase), "Abyss", 0x3CFF78),
        new(new Regex("Irradiat", RegexOptions.IgnoreCase), "Irradiated", 0xC8FF00),
        new(new Regex("Sanctum|Sanctif", RegexOptions.IgnoreCase), "Sanctum", 0xFFFFFF),
        new(new Regex("Incursion|Temple", RegexOptions.IgnoreCase), "Incursion", 0xFF8C5A),
        // Conquerors of Wraeclast: haritadaki lig icerigi "Open all Supply Chests". Simge tablosunda tek lig karsilasmasi
        // simgesi var (ConquerorsEncounter / ...Inactive, 17.12.2026 bellekte); simgesiz sandiklar yoluyla isaretleniyor.
        new(new Regex("^Conquerors(Encounter|Supply)", RegexOptions.IgnoreCase), "Supplies", 0xD2B48C),
    };

    /// <summary>Gorunen ad; bilinmeyen simge icin kimligin kendisi.</summary>
    internal static string Label(string id) => Kinds.FirstOrDefault(k => k.Pattern.IsMatch(id)).Label ?? id;

    /// <summary>0xRRGGBB; bilinmeyen simge gri.</summary>
    internal static int Rgb(string id)
    {
        var kind = Kinds.FirstOrDefault(k => k.Pattern.IsMatch(id));
        return kind.Label is null ? 0xC8C8C8 : kind.Rgb;
    }

    /// <summary>Kullanilmis / bitmis halin adinda gecen kelimeler: bu simgeler haritadan siliniyor.</summary>
    // "Deactiv": Expedition 1.0 tasi bitince Expedition2RemnantActive -> Expedition2RemnantDeactivated (16.12.2026).
    private static readonly string[] UsedWords = { "Inactive", "Deactiv", "NotActive", "Used", "Complete", "Opened", "Open", "Done", "Finished", "Depleted", "Collected", "Taken", "Dead" };

    /// <summary>Simge adi kullanilmis / bitmis bir hali gosteriyor mu (ornegin "ShrineInactive").</summary>
    internal static bool LooksUsed(string id) => UsedWords.Any(w => id.Contains(w, StringComparison.OrdinalIgnoreCase));

    /// <summary>Bilinen mekanik: varsayilan acik. Kullanilmis halleri kapali.</summary>
    internal static bool DefaultOn(string id) => Kinds.Any(k => k.Pattern.IsMatch(id)) && !LooksUsed(id);

    /// <summary>Shrine alinmis mi: Shrine bileseni +0x24 = 1 (PoE1'de dogrulandi; PoE2'de gunluge yaziliyor).</summary>
    internal static bool ShrineTaken(IntPtr h, ulong shrine)
    {
        var b = new byte[4];
        return EntityReader.Read(h, shrine + 0x24, b) && BitConverter.ToInt32(b, 0) == 1;
    }

    /// <summary>Simge adi; gizliyse ya da okunamazsa null.</summary>
    internal static string? ReadId(IntPtr h, ulong icon)
    {
        var hidden = new byte[4];
        if (EntityReader.Read(h, icon + 0x3C, hidden) && BitConverter.ToInt32(hidden, 0) == 1) { return null; }

        var row = Ptr(h, icon + 0x20);
        var text = Ptr(h, row);
        if (text < 0x10000) { return null; }

        var raw = new byte[96];
        if (!EntityReader.Read(h, text, raw)) { return null; }
        var s = Encoding.Unicode.GetString(raw);
        var end = s.IndexOf('\0');
        if (end >= 0) { s = s[..end]; }
        return s.Length is > 0 and <= 40 && s.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') ? s : null;
    }

    /// <summary>
    ///     Expedition isaretinin turu ve sayisi: Animated bileseni +0x288 bir nesneyi gosteriyor, yolu
    ///     ".../Expedition/chestmarker_signpost_03.ao", "elitemarker_02.ao", "monstermarker_03.ao". Sondaki
    ///     sayi etikete yaziliyor ("Elite 3"; sandik isaretleri kullanici istegiyle cizilmiyor). Canli gozlem 06.12.2026; sayinin "slot" oldugu oyunda dogrulanmadi.
    /// </summary>
    internal static string? MarkerLabel(IntPtr h, ulong animated)
    {
        var target = Ptr(h, animated + 0x288);
        if (target < 0x10000 || EntityReader.ReadInfo(h, target) is not { } info) { return null; }

        var m = Regex.Match(info.Path, @"/(?<kind>elite|monster|artifact|logbook)[a-z0-9_]*?(?:_(?<n>\d+))?\.ao$", RegexOptions.IgnoreCase);
        if (!m.Success) { return null; }

        var kind = char.ToUpperInvariant(m.Groups["kind"].Value[0]) + m.Groups["kind"].Value[1..].ToLowerInvariant();
        return m.Groups["n"].Success ? $"{kind} {int.Parse(m.Groups["n"].Value)}" : kind;
    }

    /// <summary>
    ///     Varligin gorunen adi ("Meteoric Shrine"): Render bileseni +0x160. Canli dogrulama 06.12.2026, sadece
    ///     Shrine varliginda dolu (PoE1'de +0x148 idi). Bellekte std::wstring ya da isaretci; ikisi de deneniyor.
    /// </summary>
    internal static string? ReadDisplayName(IntPtr h, ulong render)
    {
        var at = render + 0x160;
        var head = new byte[0x20];
        if (!EntityReader.Read(h, at, head)) { return null; }

        var length = BitConverter.ToInt64(head, 0x10);
        var capacity = BitConverter.ToInt64(head, 0x18);
        if (length is >= 2 and <= 60 && capacity >= length)
        {
            if (Wide(h, capacity >= 8 ? Ptr(h, at) : at) is { } s) { return s; }
        }

        return Wide(h, Ptr(h, at));
    }

    private static string? Wide(IntPtr h, ulong address)
    {
        if (address < 0x10000) { return null; }
        var raw = new byte[128];
        if (!EntityReader.Read(h, address, raw)) { return null; }
        var s = Encoding.Unicode.GetString(raw);
        var end = s.IndexOf('\0');
        if (end >= 0) { s = s[..end]; }
        return s.Length is >= 3 and <= 60 && s.All(c => c >= ' ' && c < 0x2000) ? s : null;
    }

    /// <summary>
    ///     Sandik acildi mi: Chest bileseni +0x158 = sandik verisi (isaretci), +0x160 = acildi (1). PoE2'de oyunda
    ///     dogrulanmadi (17.12.2026); yapi beklenene benzemiyorsa null, o zaman sandik cizilmeye devam ediyor.
    /// </summary>
    internal static bool? ChestOpened(IntPtr h, ulong chest)
    {
        var b = new byte[9];
        if (!EntityReader.Read(h, chest + 0x158, b)) { return null; }
        return PlayerChain.LooksLikePointer(BitConverter.ToUInt64(b, 0)) && b[8] <= 1 ? b[8] == 1 : null;
    }

    private static ulong Ptr(IntPtr h, ulong address)
    {
        var b = new byte[8];
        return address >= 0x10000 && EntityReader.Read(h, address, b) ? BitConverter.ToUInt64(b, 0) : 0;
    }
}