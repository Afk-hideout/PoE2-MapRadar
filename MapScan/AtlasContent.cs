using System.Text;

namespace Poe2Map;

/// <summary>
///     Atlas dugumunun icerik simgeleri (18.12.2026 canli olculdu): dugum ogesinin 2.-3. kat cocuklari icerik simgesi;
///     simge ogesi +0x308 -> icerik satiri, satir+0 -> kimlik (UTF-16 ya da tek baytlik). "IncreasedSupplies" = War Supplies
///     ("Abundant with War Supplies"); ayni simgede +0x2C8 adi, +0x2E8 aciklamasi duruyor. Ilk olcumde 398
///     dugumden 4'unde vardi (Burial Bog, Reservoir, Headland, Trenches).
/// </summary>
internal static class AtlasContent
{
    internal const int ContentRow = 0x308;
    internal const string WarSupplies = "IncreasedSupplies";

    /// <summary>Dugumdeki icerik kimlikleri; okunamayanlar atlanir.</summary>
    internal static List<string> Ids(IntPtr h, ulong node)
    {
        var ids = new List<string>();
        var level = new List<ulong> { node };
        for (var depth = 1; depth <= 3 && level.Count > 0; depth++)
        {
            var next = new List<ulong>();
            foreach (var element in level)
            {
                foreach (var child in AtlasReader.Children(h, element))
                {
                    next.Add(child);
                    if (depth >= 2 && Id(h, child) is { } id && !ids.Contains(id)) { ids.Add(id); }
                }
            }

            level = next.Count > 64 ? next.Take(64).ToList() : next;
        }

        return ids;
    }

    private static string? Id(IntPtr h, ulong element)
    {
        var row = Ptr(h, element + ContentRow);
        var text = Ptr(h, row);
        if (text == 0) { return null; }
        var raw = new byte[96];
        if (!EntityReader.Read(h, text, raw)) { return null; }
        // kimlik kimi satirda UTF-16 (PowerfulMapBoss), kiminde tek baytlik (IncreasedSupplies, 18.12.2026)
        return Clean(Encoding.Unicode.GetString(raw)) ?? Clean(Encoding.ASCII.GetString(raw));
    }

    private static string? Clean(string s)
    {
        var end = s.IndexOf('\0');
        if (end >= 0) { s = s[..end]; }
        return s.Length is >= 3 and <= 46 && s.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') ? s : null;
    }

    private static ulong Ptr(IntPtr h, ulong address)
    {
        if (address < 0x10000) { return 0; }
        var b = new byte[8];
        var v = EntityReader.Read(h, address, b) ? BitConverter.ToUInt64(b, 0) : 0;
        // dat satirlari paketli: satir ve dizgi adresleri 8'e hizali olmayabiliyor (IncreasedSupplies satiri ...E82)
        return v is >= 0x10000 and <= 0x7FFFFFFFFFFF ? v : 0;
    }
}
