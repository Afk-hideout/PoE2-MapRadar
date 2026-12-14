namespace Poe2Map;

/// <summary>
///     Ritual sunaklari. Sunagin kendisi (Metadata/Terrain/Leagues/Ritual/RitualRuneObject) haritaya girer girmez
///     uyanik listede (13.12.2026 MapWillow: girisin ikinci saniyesinde uc sunagin ucu de vardi, 8000 birim uzaktaki dahil). Ama
///     MinimapIcon bileseni yok; simgeli kopyasi (RitualRuneInteractable, simge "RitualRune") yalniz yaklasinca geliyor.
///     Bu yuzden sunak, kendi Render konumundan "RitualRune" isaretiyle ciziliyor; ayni konumdaki simgeli kopya ayrica
///     cizilmiyor. Bitmis sunak cizilmiyor: sunagin StateMachine durum vektorunun ilk degeri 0 = baslamadi, 1-2 = suruyor,
///     3 = bitti (13.12.2026 MapWillow canli: kopyanin simgesi "RitualRuneFinished" olurken sunagin degeri 2 -> 3 oldu;
///     kopya, isik ve sunak ayni noktada). Yedek olarak kopyanin simgesi kullanilmis hale donerse de sunak bitti sayiliyor.
/// </summary>
internal sealed partial class OverlayForm
{
    private const string RitualFolder = "/Leagues/Ritual/";
    private const string RitualAltarPath = "/Leagues/Ritual/RitualRuneObject";
    private const string RitualAltarIcon = "RitualRune";

    // StateMachine bileseni +0x160: durum vektoru (bas, son), ilk deger int. Sunakta 3 = ritual bitti.
    private const ulong StateMachineStates = 0x160;
    private const int RitualFinishedState = 3;

    // Sunak ile simgeli kopyasinin eslesme uzakligi (dunya birimi). Bir haritadaki sunaklar bundan cok uzak.
    private const float RitualPairDistance = 1000f;

    private readonly HashSet<ulong> doneAltars = new();

    /// <summary>
    ///     Sunaklari cizilecekler listesine ekler; yakinindaki simgeli kopyayi listeden cikarir. Tur ogrenilmediyse
    ///     sunak adsiz listeye girer ve NameRitualAltars ona da tur yazar.
    /// </summary>
    private void AddRitualAltars(
        IntPtr h,
        List<(ulong Render, int? State)> altars,
        List<(ulong Render, string? Id)> icons,
        Dictionary<ulong, (string Id, string Label)> found,
        List<ulong> unnamed)
    {
        foreach (var (altar, state) in altars)
        {
            if (this.doneAltars.Contains(altar) || ReadGround(h, altar) is not { } at) { continue; }

            var paired = icons.Where(i => ReadGround(h, i.Render) is { } p &&
                                          Math.Abs(p.X - at.X) < RitualPairDistance &&
                                          Math.Abs(p.Y - at.Y) < RitualPairDistance).ToList();
            if (state >= RitualFinishedState || paired.Any(i => i.Id is { } id && MechanicIcons.LooksUsed(id)))
            {
                this.doneAltars.Add(altar);
                CrashLog.Write($"ritual sunagi bitti: ({at.X:F0}, {at.Y:F0}) durum {state?.ToString() ?? "?"}, simge {string.Join(", ", paired.Select(i => i.Id ?? "gizli"))}", null);
                continue;
            }

            foreach (var (render, _) in paired)
            {
                found.Remove(render);
                unnamed.Remove(render);
            }

            if (this.ritualKind is { } kind) { found[altar] = (RitualAltarIcon, kind); }
            else
            {
                found[altar] = (RitualAltarIcon, "Ritual");
                unnamed.Add(altar);
            }
        }
    }

    /// <summary>Sunagin durumu: StateMachine durum vektorunun ilk degeri; okunamazsa null.</summary>
    private static int? RitualState(IntPtr h, EntityReader.EntityInfo info)
    {
        if (!info.Components.TryGetValue("StateMachine", out var machine)) { return null; }

        var range = new byte[16];
        if (!EntityReader.Read(h, machine + StateMachineStates, range)) { return null; }

        var first = BitConverter.ToUInt64(range, 0);
        var last = BitConverter.ToUInt64(range, 8);
        if (!PlayerChain.LooksLikePointer(first) || last < first + 4 || last - first > 0x400) { return null; }

        var value = new byte[4];
        return EntityReader.Read(h, first, value) ? BitConverter.ToInt32(value, 0) : null;
    }

    /// <summary>Render bileseninin yerdeki konumu (dunya birimi); okunamazsa ya da bozuksa null.</summary>
    private static (float X, float Y)? ReadGround(IntPtr h, ulong render)
    {
        var buffer = new byte[8];
        if (!EntityReader.Read(h, render + EntityReader.RenderPosition, buffer)) { return null; }

        var x = BitConverter.ToSingle(buffer, 0);
        var y = BitConverter.ToSingle(buffer, 4);
        return float.IsFinite(x) && float.IsFinite(y) && x > 0 && y > 0 ? (x, y) : null;
    }

    /// <summary>
    ///     Bir sunagin yazisi ("Contaminated Ritual Altar") yerde gorunur olunca tur ogrenilir ve o haritadaki BUTUN
    ///     sunaklara yazilir (kullanici: bir haritada farkli tur ritual olamaz). Tur, ilk sunaga yaklasilana kadar
    ///     bilinmiyor: yazi yalniz ekrandaki nesneler icin var.
    /// </summary>
    private void NameRitualAltars(IntPtr h, List<ulong> unnamed)
    {
        if (unnamed.Count == 0 || this.Player is not { } player || this.MapElement == 0 || DateTime.UtcNow < this.nextLabelSearch) { return; }
        this.nextLabelSearch = DateTime.UtcNow.AddSeconds(2);

        var near = new List<(ulong Render, double Distance)>();
        var buffer = new byte[8];
        foreach (var render in unnamed)
        {
            if (!EntityReader.Read(h, render + EntityReader.RenderPosition, buffer)) { continue; }
            var dx = BitConverter.ToSingle(buffer, 0) - player.X;
            var dy = BitConverter.ToSingle(buffer, 4) - player.Y;
            var distance = Math.Sqrt((dx * dx) + (dy * dy));
            if (distance < 3500) { near.Add((render, distance)); }
        }

        if (near.Count == 0) { return; }

        var texts = UiText.Find(h, this.MapElement, new System.Text.RegularExpressions.Regex(@"Ritual Altar\s*$"));
        var kinds = texts
            .Select(t => t.Replace("Ritual Altar", "", StringComparison.Ordinal).Trim())
            .Select(k => k.Length == 0 ? "Ritual" : $"{k} Ritual")
            .Distinct()
            .ToList();

        // Bir haritada butun sunaklar ayni turde: ilk gorulen tur haritadaki hepsinin adi olur.
        if (kinds.Count > 0 && this.ritualKind is null)
        {
            this.ritualKind = kinds[0];

            // Tur, uzaktan okunabilen bir seyle (sunagin modeli) eslesiyor mu diye: ogrenilen turle birlikte modeller yaziliyor.
            CrashLog.Write($"ritual turu ogrenildi: {kinds[0]}  sunak modelleri: {string.Join(", ", this.RitualModels(h).Distinct())}", null);
        }
    }

    /// <summary>Alandaki ritual nesnelerinin model adlari (Animated bileseni +0x190 -> yazi), tur ile karsilastirmak icin.</summary>
    private IEnumerable<string> RitualModels(IntPtr h)
    {
        lock (this.mechanicCache)
        {
            foreach (var info in this.mechanicCache.Values)
            {
                if (info is null || !info.Path.Contains("/Ritual/", StringComparison.Ordinal) ||
                    !info.Components.TryGetValue("Animated", out var animated)) { continue; }

                var pointer = new byte[8];
                if (!EntityReader.Read(h, animated + 0x190, pointer)) { continue; }
                var text = new byte[64];
                if (!EntityReader.Read(h, BitConverter.ToUInt64(pointer, 0), text)) { continue; }
                var s = System.Text.Encoding.ASCII.GetString(text).Split('\0')[0];
                if (s.Length > 3) { yield return $"{System.IO.Path.GetFileName(info.Path)}={s}"; }
            }
        }
    }
}
