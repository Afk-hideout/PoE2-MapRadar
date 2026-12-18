using System.Text;

namespace Poe2Map;

/// <summary>
///     Player Hideout dugumunun odulu (18.12.2026 canli olculdu). Dugumun kimligi PlayerAtlasHideout, icerik simgesi
///     PlayerSubmittedHideout. Odul dugumun kendi verisinde duruyor; ustune gelmek gerekmiyor:
///     dugum ogesi +0x3F8 -> EndgamePlayerHideoutRewards.dat satiri, +0x400 -> o tablonun nesnesi (+8 -> dosya adi).
///     Satir paketli (0x4B bayt): +0x00 kimlik ("CurrencyModValuesx3"), +0x1E gorunen ad ("3x Divine Orb", UTF-16),
///     +0x27 nadirlik satiri (+0 kimlik "HideoutRewardsCommon" / "HideoutRewardsScarce").
///     Ayni dugumde +0x320 -> hideout turu (+8 adi, "Apex of Divinity Hideout"), +0x3D8 sahibin hesap adi (okunmuyor).
///     Ofsetler sabit kullanilmiyor: tablo nesnesi dosya adindan bulunuyor, satir hemen onundeki isaretci. Yama
///     ofseti kaydirirsa arama yeniden buluyor; bulunamazsa null (radar odulsuz cizer).
/// </summary>
internal static class AtlasHideout
{
    internal const string NodeId = "PlayerAtlasHideout";
    private const string RewardTable = "EndgamePlayerHideoutRewards.dat";
    private const int SearchFrom = 0x300;
    private const int SearchTo = 0x600;
    private const int RewardName = 0x1E;
    private const int RewardTier = 0x27;

    // son bulunan tablo ofseti (dugum ogesine gore); once o deneniyor
    private static int tableOffset = 0x400;

    internal readonly record struct Reward(string Name, bool Scarce);

    internal static bool IsHideout(AtlasReader.Node node) => node.Id == NodeId;

    /// <summary>Dugumun odulu; okunamazsa null.</summary>
    internal static Reward? Read(IntPtr h, ulong element)
    {
        var at = IsRewardTable(h, element, tableOffset) ? tableOffset : Find(h, element);
        if (at < 0) { return null; }
        tableOffset = at;

        var row = Ptr(h, element + (ulong)at - 8);
        if (row == 0) { return null; }
        var name = Text(h, Ptr(h, row + RewardName));
        if (name is null) { return null; }
        var tier = Text(h, Ptr(h, Ptr(h, row + RewardTier)));
        return new Reward(name, tier?.EndsWith("Scarce", StringComparison.Ordinal) == true);
    }

    private static int Find(IntPtr h, ulong element)
    {
        for (var off = SearchFrom; off < SearchTo; off += 8)
        {
            if (IsRewardTable(h, element, off)) { return off; }
        }

        return -1;
    }

    private static bool IsRewardTable(IntPtr h, ulong element, int off) =>
        Text(h, Ptr(h, Ptr(h, element + (ulong)off) + 8)) is { } file && file.EndsWith(RewardTable, StringComparison.Ordinal);

    /// <summary>UTF-16 (olmazsa tek baytlik) yazi; yazdirilamayan karakter varsa null.</summary>
    private static string? Text(IntPtr h, ulong address)
    {
        if (address == 0) { return null; }
        var raw = new byte[160];
        if (!EntityReader.Read(h, address, raw)) { return null; }
        return Clean(Encoding.Unicode.GetString(raw)) ?? Clean(Encoding.ASCII.GetString(raw));
    }

    private static string? Clean(string s)
    {
        var end = s.IndexOf('\0');
        if (end < 0) { return null; }
        s = s[..end];
        // yalniz yazdirilabilir ASCII: tek baytlik yazi UTF-16 diye cozulurse cikan anlamsiz karakterler elensin
        return s.Length is >= 2 and <= 72 && s.All(c => c is >= ' ' and <= '~') ? s : null;
    }

    private static ulong Ptr(IntPtr h, ulong address)
    {
        if (address < 0x10000) { return 0; }
        var b = new byte[8];
        var v = EntityReader.Read(h, address, b) ? BitConverter.ToUInt64(b, 0) : 0;
        // dat satirlari paketli: satir adresleri 8'e hizali olmayabiliyor
        return v is >= 0x10000 and <= 0x7FFFFFFFFFFF ? v : 0;
    }
}
