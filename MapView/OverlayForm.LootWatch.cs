using System.Drawing.Drawing2D;

namespace Poe2Map;

/// <summary>
///     Izlenen unique'ler (Loot sekmesindeki liste): adi listedekilerden birini iceren yerdeki unique'in etiketi
///     kare icine alinir ve oyuncudan ona yol cizilir. Yol, cikis yollariyla ayni mesafe haritasindan (FlowField,
///     OverlayForm.Paths.cs) cikiyor: esya basina bir kez kurulur, cizimde her karede yalniz yol cikarilir.
/// </summary>
internal sealed partial class OverlayForm
{
    private sealed class LootRoute
    {
        internal required FlowField Field;
        internal required int Version;
        internal required float X;
        internal required float Y;
        internal int LastCell = -1;
        internal PointF[] Points = Array.Empty<PointF>();
    }

    private volatile string[] lootWatch = Array.Empty<string>();
    private Dictionary<ulong, LootRoute> lootRoutes = new();

    /// <summary>Adinin bir parcasi bu listede olan unique'ler izlenir (buyuk/kucuk harf farksiz).</summary>
    internal void SetLootWatch(IEnumerable<string> names)
    {
        this.lootWatch = names.Select(n => n.Trim()).Where(n => n.Length > 0).ToArray();
        this.Invalidate();
    }

    /// <summary>Izlenen yer esyalari icin mesafe haritasi kurar; maliyet izgarasi yoksa (alan yeni yuklendi) bekler.</summary>
    private void BuildLootRoutes(IntPtr h, List<ulong> renders)
    {
        var version = Volatile.Read(ref this.costVersion);
        var grid = this.costGrid;
        var width = this.costWidth;
        var height = this.costHeight;
        var old = this.lootRoutes;
        var next = new Dictionary<ulong, LootRoute>();
        var buffer = new byte[8];

        if (grid is not null)
        {
            foreach (var render in renders)
            {
                if (!EntityReader.Read(h, render + EntityReader.RenderPosition, buffer)) { continue; }
                var x = BitConverter.ToSingle(buffer, 0);
                var y = BitConverter.ToSingle(buffer, 4);
                if (!float.IsFinite(x) || !float.IsFinite(y) || x <= 0 || y <= 0) { continue; }

                // Ayni yer ve ayni izgara: eski mesafe haritasi gecerli (esya hareket etmiyor).
                next[render] = old.TryGetValue(render, out var r) && r.Version == version && r.X == x && r.Y == y
                    ? r
                    : new LootRoute { Field = FlowField.Build(grid, width, height, x, y), Version = version, X = x, Y = y };
            }
        }

        this.lootRoutes = next;
    }

    private void PaintLootRoutes(Graphics g, Matrix transform, IEnumerable<ulong> renders)
    {
        if (this.Player is not { } player) { return; }

        var routes = this.lootRoutes;
        var playerCell = ((int)(player.Y / PlayerPos.UnitsPerCell) / FlowField.Factor * 100000) +
                         ((int)(player.X / PlayerPos.UnitsPerCell) / FlowField.Factor);
        using var pen = new Pen(Color.FromArgb(255, 60, 60), PathWidth) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };

        foreach (var render in renders)
        {
            if (!routes.TryGetValue(render, out var route)) { continue; }

            var dx = (route.X - player.X) / PlayerPos.UnitsPerCell;
            var dy = (route.Y - player.Y) / PlayerPos.UnitsPerCell;
            if ((dx * dx) + (dy * dy) < ReachedCells * ReachedCells) { continue; }

            if (route.LastCell != playerCell)
            {
                var path = route.Field.PathFrom(player.X, player.Y);
                if (path.Count > 0) { path.Add(new PointF(route.X / PlayerPos.UnitsPerCell, route.Y / PlayerPos.UnitsPerCell)); }
                route.Points = path.Select(q => new PointF(q.X + this.MapOffsetX, q.Y + this.MapOffsetY)).ToArray();
                route.LastCell = playerCell;
            }

            if (route.Points.Length < 2) { continue; }
            var points = (PointF[])route.Points.Clone();
            transform.TransformPoints(points);
            g.DrawLines(pen, points);
        }
    }
}
