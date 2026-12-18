namespace Poe2Map;

/// <summary>
///     Conquerors of Wraeclast: haritadaki lig icerigi "Open all Supply Chests" (oyunun harita icerigi tablosu, 17.12.2026).
///     Lig karsilasmasinin simgesi ConquerorsEncounter (bitince ...Inactive) MechanicIcons'ta "Supplies" olarak cizilir.
///     Simgesi olmayan sandiklar yollarindan bulunuyor: Chests.dat'ta tek Supplies sandigi var,
///     Metadata/Chests/Conquerors/SuppliesChestCampaign (adi "Supplies"); haritadaki adi farkli olabilir diye yolda
///     "Conquerors" ve "Suppl" geciyorsa yeterli. Acilan sandik (Chest +0x160) haritadan siliniyor. Bunlarin hicbiri
///     haritada oyunda dogrulanmadi: ilk gorulen varlik ve durum degisiklikleri gunluge yaziliyor ("lig varligi").
/// </summary>
internal sealed partial class OverlayForm
{
    private const string SupplyChestIcon = "ConquerorsSupplyChest";
    private const string SupplyChestLabel = "Supply Chest";

    private static bool IsSupplyChestPath(string path) =>
        path.Contains("Conquerors", StringComparison.Ordinal) &&
        path.Contains("Suppl", StringComparison.OrdinalIgnoreCase) &&
        !path.StartsWith("Metadata/Monsters/", StringComparison.Ordinal);

    private static bool IsLeagueIcon(string icon) => icon.StartsWith("Conquerors", StringComparison.Ordinal);

    /// <summary>Lig simgelerinde StateMachine'in ilk degeri de duruma ekleniyor: bitis boyle gunlukten okunacak.</summary>
    private static string LeagueStateNote(IntPtr h, string icon, EntityReader.EntityInfo info) =>
        IsLeagueIcon(icon) ? $"|durum={RitualState(h, info)?.ToString() ?? "-"}" : "";

    /// <summary>Simgesiz Supply Chest: cizilecekse listeye ekler. Bu varlik bir Supply Chest ise true.</summary>
    private bool AddSupplyChest(
        IntPtr h,
        ulong entity,
        EntityReader.EntityInfo info,
        Dictionary<ulong, (string Id, string Label)> found,
        HashSet<string> seen,
        Func<string, bool> enabled,
        HashSet<ulong> drawnEntities)
    {
        if (info.IsMonster ||
            !IsSupplyChestPath(info.Path) ||
            info.Components.ContainsKey("MinimapIcon") ||
            !info.Components.TryGetValue("Render", out var render) ||
            !EntityReader.OwnedBy(h, render, entity)) { return false; }

        seen.Add(SupplyChestIcon);
        var opened = info.Components.TryGetValue("Chest", out var chest) ? MechanicIcons.ChestOpened(h, chest) : null;
        var state = $"{SupplyChestIcon}|acik={(opened is { } o ? (o ? "evet" : "hayir") : "?")}";
        if (!this.mechanicState.TryGetValue(render, out var before) || before != state)
        {
            this.mechanicState[render] = state;
            CrashLog.Write(
                before is null
                    ? $"lig varligi: {state}  ({info.Path}){PositionNote(h, render)}"
                    : $"mekanik durumu degisti: {before} -> {state}  ({System.IO.Path.GetFileName(info.Path)})",
                null);
        }

        this.NoteSupplyChestNow(h, render, opened == true);
        if (!enabled(SupplyChestIcon) || opened == true) { return true; }

        found[render] = (SupplyChestIcon, SupplyChestLabel);
        drawnEntities.Add(entity);
        return true;
    }
}
