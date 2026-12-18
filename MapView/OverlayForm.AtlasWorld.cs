namespace Poe2Map;

/// <summary>
///     Atlasta ekrandan uzak haritalarin yeri. 15.12.2026 yamasindan beri oyun atlasin yalnizca bakilan cevresini
///     yukluyor ve atlasi egik bir kamerayla ciziyor; kameranin arkasinda kalan yuklu haritalara verdigi ekran yeri
///     ayna gibi ters (16.12.2026 canli, 40 olcum: merkezden 5 ekrandan uzak yuklu haritalarin %57'si gercek yonun
///     tersinde, 3-5 ekrana kadar 3609 haritada 1). Bu yuzden:
///     - yuklu haritanin oyundaki yeri ekrana yakinsa (TrustScreens) kullaniliyor;
///     - daha uzaktaki ya da hic yuklenmemis harita, ekran ortasindaki haritalardan her ucuncu karede cikarilan
///       izgara -> ekran afin uyumuyla (atlasModel) yerlestiriliyor. Egik kamerada duz cizgi duz kaldigi icin
///       merkezden bakan yon dogru, uzaklik yaklasik (canli: 2-6 bin piksel otedeki haritalara yon hatasi ortanca
///       0.6, %99'u 4.7 derecenin altinda). Oklar yalnizca yonu kullaniyor.
///     Onceki yontem (ilk atlas gorunumunu duz zemin sayip her haritanin "dunya" yerini kaydetmek) ters ve ufka yakin
///     yerlerle bozuldu (16.12.2026: komsu haritalarin kayitli uzakligi ortanca 391 yerine 140, en cok 5 milyon; ok
///     atlas kaydirilinca donmuyordu). O kayitlar artik okunmuyor.
/// </summary>
internal sealed partial class OverlayForm
{
    /// <summary>Uyum icin ekran ortasinda okunan yuklu harita sayisi.</summary>
    private const int ModelSample = 40;

    /// <summary>Uyumun once arandigi bolge: merkezden ekranin bu kadari (0.3 = genisligin ve yuksekligin %60'i).</summary>
    private const float ModelCore = 0.3f;

    /// <summary>Oyunun verdigi yer, merkezden bu kadar ekran uzakliga kadar (ve model ters demiyorsa) dogru sayiliyor.</summary>
    private const float TrustScreens = 3f;

    /// <summary>Bundan uzaktaki (merkezden, ekran cinsinden) dugumlerin ogesi her karede okunmuyor; yeri modelden.</summary>
    private const float FarCullScreens = 1.5f;

    /// <summary>Modelden gelen yer bu uzakliga kisaltiliyor: yon degismiyor, cok buyuk sayilar cizimi bozmuyor.</summary>
    private const float ModelScreens = 10f;

    private double[]? atlasModel;
    private bool atlasModelLogged;
    private bool atlasPointersLogged;
    private DateTime nextFullModelScan = DateTime.MinValue;
    private List<AtlasReader.Node> atlasKnown = new();
    private HashSet<(int, int)> atlasLoaded = new();

    /// <summary>Merkezden ekran cinsinden uzaklik (0.5 = ekranin kenari).</summary>
    private static float Screens(Size size, float x, float y) =>
        Math.Max(Math.Abs(x - (size.Width / 2f)) / size.Width, Math.Abs(y - (size.Height / 2f)) / size.Height);

    /// <summary>Arayuz is parcacigi, uc karede bir: ekran ortasindaki yuklu haritalardan izgara -> ekran afin uyumu.</summary>
    private void UpdateAtlasModel(IntPtr h, List<AtlasReader.Node> built, UiFinder.Projector projector, Size size)
    {
        var core = new List<(double X, double Y, double U, double V)>(ModelSample);
        var near = new List<(double X, double Y, double U, double V)>();
        var reads = 0;

        void Take(IEnumerable<AtlasReader.Node> candidates, int maxReads)
        {
            foreach (var n in candidates)
            {
                if (core.Count >= ModelSample || reads >= maxReads) { return; }
                reads++;
                if (UiFinder.Reread(h, n.Element) is not { } e || projector.Center(e) is not { } c) { continue; }
                var s = Screens(size, c.X, c.Y);
                if (s > 1) { continue; }
                // Dugum listesi 0.7 saniyede bir okunuyor; havuzdaki oge bu arada baska haritaya gecmis olabilir.
                if (AtlasReader.GridOf(h, n.Element) != (n.X, n.Y)) { continue; }
                (s <= ModelCore ? core : near).Add((n.X, n.Y, c.X, c.Y));
            }
        }

        // Onceki modelin ortaya yakin dedigi haritalar (okumasiz hesapla siralaniyor). Model yoksa ya da tutmadiysa
        // butun liste; bu en fazla yarim saniyede bir (1500 harita ~5 ms).
        if (this.atlasModel is { } old)
        {
            Take(built
                .Select(n => (Node: n, At: Homography.Apply(old, n.X, n.Y)))
                .Where(t => t.At is { } p && Screens(size, (float)p.X, (float)p.Y) <= 1.1f)
                .OrderBy(t => Screens(size, (float)t.At!.Value.X, (float)t.At!.Value.Y))
                .Select(t => t.Node), 160);
        }

        if (core.Count < 12 && DateTime.UtcNow >= this.nextFullModelScan)
        {
            this.nextFullModelScan = DateTime.UtcNow.AddMilliseconds(500);
            Take(built, int.MaxValue);
        }

        // Cok yakinlasinca ortada az harita kaliyor: o zaman ekranin tamami ve cevresi.
        var pairs = core.Count >= 12 ? core : core.Concat(near).ToList();
        var fit = pairs.Count >= 8 ? Homography.FitAffineRobust(pairs, 8) : null;

        // Hata izgara birimiyle olculuyor (yakinlastirmadan bagimsiz); komsu haritalar 3-4 izgara arada.
        var gridPx = fit is { } f ? Math.Sqrt(Math.Abs((f.H[0] * f.H[4]) - (f.H[1] * f.H[3]))) : 0;
        var good = fit is { } ok && gridPx > 1 && ok.Error <= 1.5 * gridPx;
        this.atlasModel = good ? fit!.Value.H : null;

        if (!this.atlasModelLogged)
        {
            this.atlasModelLogged = true;
            CrashLog.Write(
                $"atlas modeli: {pairs.Count} harita ({core.Count} ortada, {reads} okuma), hata " +
                (fit is { } l ? $"{l.Error:0.0} px = {l.Error / Math.Max(gridPx, 1e-9):0.00} izgara" : "-") +
                (good ? "" : ", KULLANILMIYOR"), null);
        }
    }

    /// <summary>Izgara yerinden modelin ekran yeri; cok uzaksa yonu korunarak kisaltilmis.</summary>
    private PointF? ModelPoint(Size size, (int X, int Y) cell)
    {
        if (this.atlasModel is not { } m || Homography.Apply(m, cell.X, cell.Y) is not { } p) { return null; }

        var cx = size.Width / 2f;
        var cy = size.Height / 2f;
        var screens = Screens(size, (float)p.X, (float)p.Y);
        var k = screens > ModelScreens ? ModelScreens / screens : 1;
        return new PointF((float)(cx + ((p.X - cx) * k)), (float)(cy + ((p.Y - cy) * k)));
    }

    /// <summary>
    ///     Yuklu haritanin ekran yeri: ekran ve hemen cevresinde oyunun verdigi yer; TrustScreens'e kadar model ters
    ///     demiyorsa yine o; daha uzakta (ya da ters) modelin yeri.
    /// </summary>
    private PointF? AtlasPlace(Size size, (int, int) cell, (float X, float Y) game)
    {
        var screens = Screens(size, game.X, game.Y);
        if (screens <= 1) { return new PointF(game.X, game.Y); }

        var model = this.ModelPoint(size, cell);
        if (screens <= TrustScreens && (model is not { } m || SameWay(size, game.X, game.Y, m.X, m.Y)))
        {
            return new PointF(game.X, game.Y);
        }

        return model;
    }

    /// <summary>Iki nokta merkezden bakinca 30 dereceden az ayri mi.</summary>
    private static bool SameWay(Size size, float x1, float y1, float x2, float y2)
    {
        double cx = size.Width / 2f, cy = size.Height / 2f;
        var a = Math.Atan2(y1 - cy, x1 - cx) - Math.Atan2(y2 - cy, x2 - cx);
        a = Math.Abs(Math.IEEERemainder(a, 2 * Math.PI));
        return a <= Math.PI / 6;
    }

    /// <summary>
    ///     Yuklu olmayan (uzaktaki) bilinen haritalar: hedefin yeri, aramanin ve uyari kutusunun eslesmeleri.
    ///     Ekran disindakiler oka, ekrandakiler halkaya gider.
    /// </summary>
    private void AddFarAtlasNodes(
        Graphics g, Size size, string query, string[] alerts, (int, int)[] targets,
        Dictionary<(int, int), PointF> places, List<(AtlasReader.Node Node, PointF At)> sought, float radius,
        ref int found)
    {
        if (this.atlasModel is null) { return; }

        foreach (var target in targets)
        {
            if (!places.ContainsKey(target) && this.ModelPoint(size, target) is { } p) { places[target] = p; }
        }

        if (query.Length == 0 && alerts.Length == 0) { return; }
        foreach (var node in this.atlasKnown)
        {
            var cell = (node.X, node.Y);
            if (node.Completed || node.Failed || this.atlasLoaded.Contains(cell)) { continue; }

            var match = query.Length > 0 && AtlasModel.Matches(node, query);
            var alert = alerts.Length > 0 && AlertMatch(node.Name, alerts);
            if (!match && !alert) { continue; }
            if (match) { found++; }
            if (this.ModelPoint(size, cell) is not { } p) { continue; }

            places[cell] = p;
            if (p.X < 0 || p.Y < 0 || p.X > size.Width || p.Y > size.Height) { sought.Add((node, p)); continue; }

            var color = this.BiomeColor(node.Biome);
            g.DrawEllipse(AtlasPen(color, match ? 3f : 2f), p.X - radius, p.Y - radius, radius * 2, radius * 2);
            if (alert) { MarkAtlasNode(g, p, radius, AlertPointerColor); }
            DrawAtlasText(g, node.Name, color, p.X, p.Y - radius - 17);
            if (AtlasHideout.IsHideout(node)) { this.PaintHideoutReward(g, cell, p, p.Y + radius + 4); }
        }
    }
}
