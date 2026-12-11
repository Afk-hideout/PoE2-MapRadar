namespace Poe2Map;

/// <summary>
///     Atlas ofsetlerinin TEK yeri. Ofsetler canli oyunda olculdu;
///      `MapScan atlas` komutu her birini canli oyunda yeniden sinar.
///     UI ogesinin kendi alanlari (ebeveyn, bayrak, boyut...) UiFinder'da.
/// </summary>
internal static class AtlasLayout
{
    /// <summary>UI ogesi: cocuk vektoru {ilk, son}.</summary>
    internal const int Children = 0x10;

    /// <summary>Atlas paneli: baglanti vektoru {ilk, son}, 20 baytlik kayitlar {kayit numarasi, x1, y1, x2, y2}.</summary>
    internal const int Edges = 0x590;

    internal const int EdgeStride = 20;

    /// <summary>Dugum veri blogu: ptr(ptr(dugum + Children) + DataSlot).</summary>
    internal const int DataSlot = 0x20;

    internal const int NameRow = 0x290;
    internal const int GridX = 0x2C0;      // int x, int y: dugumun kimligi
    internal const int Biome = 0x2CE;      // byte
    internal const int Status = 0x2CF;     // byte: 0x01 erisilebilir, 0x02 tamamlandi

    internal static readonly string[] BiomeNames =
    {
        "Water", "Mountain", "Grass", "Forest", "Swamp", "Desert", "Ezomyte City",
        "Faridun City", "Vaal City", "Breach City", "Ocean", "Island", "Oriath City",
    };

    internal static string BiomeName(int id) =>
        id >= 0 && id < BiomeNames.Length ? BiomeNames[id] : $"Biome {id}";
}
