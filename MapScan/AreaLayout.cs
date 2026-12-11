namespace Poe2Map;

/// <summary>
///     Alan nesnesinin (AreaInstance) icindeki yerler. Patch gunu kayan tek yer burasi.
///
///     Hepsi alan nesnesinin basina gore. Eskiden her biri kodun icinde birer sayiydi ve
///     "alan = zemin - 0x8D0" yirmi bes yerde tekrarlaniyordu. Patchten sonra biri
///     unutulursa alan 0x28 kayik turetilir: varlik listeleri tesaduf eseri tutar (onlar da
///     0x28 kaydi) ama oyuncu tutmaz. Simdi hepsi buradan okunuyor.
///
///     06.11.2026 yamasinda oyuncu bilgisi 8, ondan sonrasi (varlik listeleri, zemin) 0x28
///     kaydi:
///
///         oyuncu varligi    0x5D0 -> 0x5D8
///         uyanik varliklar  0x6F0 -> 0x718
///         uyuyan varliklar  0x700 -> 0x728
///         zemin yapisi      0x8D0 -> 0x8F8
///
///     11.12.2026 (1.0 yamasi, Steam exe 85.869.400 B) oyuncu 0x10, listeler 0x38, zemin 0x48
///     kaydi (varlik + 0x78 alan baglantisi ayni kaldi):
///
///         oyuncu varligi    0x5D8 -> 0x5E8
///         uyanik varliklar  0x718 -> 0x750
///         uyuyan varliklar  0x728 -> 0x760
///         zemin yapisi      0x8F8 -> 0x940
///
///     Bir sonraki patchte bozulursa ilk bakilacak yer: bu dort sayi. Alan baslangici
///     oyuncu varliginin + 0x78'indeki isaretciden de okunabiliyor (LocalPlayer.AreaLink);
///     zemin yapisinin adresinden o adresi cikarinca zemin ofseti kendiliginden cikar.
/// </summary>
internal static class AreaLayout
{
    /// <summary>Alan + bu = yerel oyuncu varliginin isaretcisi.</summary>
    internal const ulong LocalPlayer = 0x5E8;

    /// <summary>Alan + bu = uyanik varliklarin std::map'i.</summary>
    internal const ulong AwakeMap = 0x750;

    /// <summary>Alan + bu = uyuyan varliklarin std::map'i.</summary>
    internal const ulong SleepingMap = 0x760;

    /// <summary>Alan + bu = zemin yapisi (TerrainFinder'in yapisal olarak buldugu yapi).</summary>
    internal const ulong Terrain = 0x940;
}
