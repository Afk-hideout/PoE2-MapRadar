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
///     Bir sonraki patchte bozulursa ilk bakilacak yer: bu dort sayi. Alan baslangici
///     oyuncu varliginin + 0x78'indeki isaretciden de okunabiliyor (LocalPlayer.AreaLink);
///     zemin yapisinin adresinden o adresi cikarinca zemin ofseti kendiliginden cikar.
/// </summary>
internal static class AreaLayout
{
    /// <summary>Alan + bu = yerel oyuncu varliginin isaretcisi.</summary>
    internal const ulong LocalPlayer = 0x5D8;

    /// <summary>Alan + bu = uyanik varliklarin std::map'i.</summary>
    internal const ulong AwakeMap = 0x718;

    /// <summary>Alan + bu = uyuyan varliklarin std::map'i.</summary>
    internal const ulong SleepingMap = 0x728;

    /// <summary>Alan + bu = zemin yapisi (TerrainFinder'in yapisal olarak buldugu yapi).</summary>
    internal const ulong Terrain = 0x8F8;
}
