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

    /// <summary>
    ///     Atlas paneli: baglanti vektoru {ilk, son}, 20 baytlik kayitlar {kayit numarasi, x1, y1, x2, y2}.
    ///     1.0 yamasinda (11.12.2026) 0x590 -> 0x5E8; 15.12.2026 yamasinda 0x5E8 -> 0x5F0 (canli: 545 baglantinin
    ///     545'inin iki ucu da panelin okunan haritalari; 0x5E8 artik 20'ye bolunmeyen bir isaretci); 17.12.2026
    ///     yamasinda 0x5F0 -> 0x5F8 (EdgeCandidates yedegi buldu: "atlas paneli bulundu ... (baglantilar +0x5F8)",
    ///     dugum alanlari ayni kaldi); 24.12.2026 yamasinda 0x5F8 -> 0x648 (yedegin sinirinin disindaydi, radar atlasi
    ///     bulamadi; canli: 1092 baglanti, dugum alanlari yine ayni). Yedek o gun genis araliga cevrildi.
    /// </summary>
    internal const int Edges = 0x648;

    /// <summary>
    ///     Panel bulunamazsa baglanti vektoru 0x500..0x7F8 arasinda da araniyor, bilinen yere en yakindan baslayarak
    ///     (yama kaymasi radari durdurmasin). Dogru yer yine yapisiyla secilir: uclarin onda dokuzu panelin kendi haritalari
    ///     olmali. Yalniz 100'den cok cocuklu ogelerde deneniyor, o yuzden genis aralik ucuz.
    /// </summary>
    internal static readonly int[] EdgeCandidates =
        Enumerable.Range(0, (0x800 - 0x500) / 8).Select(i => 0x500 + (8 * i)).OrderBy(o => Math.Abs(o - Edges)).ToArray();

    internal const int EdgeStride = 20;

    /// <summary>
    ///     Dugum verisi 1.0'dan beri dugum ogesinin KENDI icinde (eskiden ptr(ptr(dugum + 0x10) + 0x20) + 0x290).
    ///     11.12.2026 olculdu: 1151 adli dugumun hepsinin izgarasi baglanti uclarina denk geliyor.
    /// </summary>
    internal const int NameRow = 0x310;
    internal const int GridX = 0x348;      // int x, int y: dugumun kimligi
    internal const int Biome = 0x356;      // byte
    internal const int Status = 0x357;     // byte: 0x01 erisilebilir, 0x02 tamamlandi; 1.0'da 0x10 biti de var (anlami bilinmiyor)

    internal static readonly string[] BiomeNames =
    {
        "Water", "Mountain", "Grass", "Forest", "Swamp", "Desert", "Ezomyte City",
        "Faridun City", "Vaal City", "Breach City", "Ocean", "Island", "Oriath City",
    };

    internal static string BiomeName(int id) =>
        id >= 0 && id < BiomeNames.Length ? BiomeNames[id] : $"Biome {id}";
}
