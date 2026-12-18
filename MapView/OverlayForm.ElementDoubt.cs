namespace Poe2Map;

/// <summary>
///     Oyun bazi sahnelerden donunce butun arayuzu yeniden kuruyor (18.12.2026: atlastan Karui Town'a gidip donunce).
///     Eski agac bellekte okunur kaliyor; harita ogesi gecerli gorunuyor ama atlas yeni agacta, eski agacin atlas
///     panelinde baglantilar duruyor, harita dugumu yok. Atlas acikken panel ust uste bulunamazsa harita ogesinden
///     suphelenilir; OverlayContext bellekteki harita ogesi adaylarindan agacinda atlas paneli olani secer.
/// </summary>
internal sealed partial class OverlayForm
{
    private int atlasMisses;
    private DateTime nextElementDoubt;

    /// <summary>Atlas acik ama harita ogesinin agacinda atlas paneli yok; OverlayContext okuyup sifirlar.</summary>
    internal volatile bool ElementDoubted;

    /// <summary>Uc aramada (yaklasik 9 sn) panel yoksa supheye dusulur; en fazla 30 saniyede bir.</summary>
    private void NoteAtlasMiss()
    {
        if (++this.atlasMisses < 3 || DateTime.UtcNow < this.nextElementDoubt) { return; }

        this.atlasMisses = 0;
        this.nextElementDoubt = DateTime.UtcNow.AddSeconds(30);
        this.ElementDoubted = true;
        CrashLog.Write("atlas acik ama paneli bulunamiyor: arayuz yeniden kurulmus olabilir, harita ogesi yeniden aranacak", null);
    }
}
