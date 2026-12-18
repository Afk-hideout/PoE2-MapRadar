namespace Poe2Map;

/// <summary>
///     Kale savasi (Conquerors of Wraeclast, 18.12.2026):
///         lig-faction = Karui         (hedefler bu faction'a gore secilir)
///         lig-hesap   = Ad#1234       (bu hesabin kaleleri dusunce uyari; yalniz bu bilgisayarda, API'ye gonderilmez)
/// </summary>
internal sealed partial class OverlaySettings
{
    internal string WarFaction { get; set; } = "Karui";
    internal string WarAccount { get; set; } = "";

    private static void ReadWarLine(OverlaySettings settings, string key, string value)
    {
        switch (key)
        {
            case "lig-faction" when CastleWarFeed.Factions.Contains(value): settings.WarFaction = value; break;
            case "lig-hesap": settings.WarAccount = value; break;
        }
    }

    private IEnumerable<string> WarLines()
    {
        yield return "";
        yield return "# Kale savasi: hedefler bu faction'a gore; hesap yalniz uyari icin (bu bilgisayarda kalir)";
        yield return $"lig-faction = {this.WarFaction}";
        yield return $"lig-hesap   = {this.WarAccount}";
    }
}
