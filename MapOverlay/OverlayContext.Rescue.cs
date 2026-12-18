namespace Poe2Map;

/// <summary>
///     Harita ogesi olu bir arayuz agacinda kaldiysa (OverlayForm.ElementDoubted) bellekteki butun harita ogesi
///     adaylarina bakilir, agacinda atlas paneli olan secilir. Oyun arayuzu yeniden kurunca eski agac bellekte okunur
///     kaliyor ve FindLargeMap onu da bulabiliyor (18.12.2026 04:55: yeniden acilan radar eski ogeyi secti).
/// </summary>
internal sealed partial class OverlayContext
{
    private void RescueElement()
    {
        this.busy = true;
        var h = this.handle;
        var old = this.overlay.MapElement;
        Task.Run(() =>
        {
            ulong pick = 0;
            var tried = 0;
            try
            {
                foreach (var e in UiFinder.MapCandidates(h))
                {
                    if (e.Address == old) { continue; }
                    tried++;
                    if (AtlasReader.FindPanel(h, e.Address) != 0) { pick = e.Address; break; }
                }
            }
            catch (Exception ex) { CrashLog.Write("harita ogesi kurtarma", ex); }

            this.Post(() =>
            {
                this.busy = false;
                CrashLog.Write(pick != 0
                    ? $"harita ogesi yenilendi: 0x{old:X} -> 0x{pick:X} (atlas eski arayuzde kalmisti, {tried} aday)"
                    : $"harita ogesi kurtarma: {tried} adayin hicbirinde atlas paneli yok", null);
                if (pick != 0) { this.overlay.MapElement = pick; }
            });
        });
    }
}
