using System.Drawing.Drawing2D;

namespace Poe2Map;

/// <summary>
///     Rota cizgisini ucuza cizer (24.12.2026). Yol hucre hucre geliyor: binlerce nokta, cogu ayni dogru uzerinde ve buyuk
///     kismi ekranin disinda; kalin cizgide GDI+ her noktanin eklemini ayri hesapliyor. Once dogru parcalarina
///     indiriliyor (yol degisince bir kez), cizerken de pencereye degmeyen parcalar atlaniyor.
/// </summary>
internal static class RouteLine
{
    [ThreadStatic]
    private static PointF[]? buffer;

    /// <summary>Noktalari, asil cizgiden en cok tolerance (hucre) ayrilan en az sayida noktaya indirir (Douglas-Peucker).</summary>
    internal static PointF[] Simplify(IReadOnlyList<PointF> points, float tolerance)
    {
        var n = points.Count;
        if (n < 3) { return points.ToArray(); }

        var keep = new bool[n];
        keep[0] = keep[n - 1] = true;
        var limit = tolerance * tolerance;
        var stack = new Stack<(int From, int To)>();
        stack.Push((0, n - 1));
        while (stack.Count > 0)
        {
            var (from, to) = stack.Pop();
            if (to - from < 2) { continue; }

            var a = points[from];
            var dx = points[to].X - a.X;
            var dy = points[to].Y - a.Y;
            var length = (dx * dx) + (dy * dy);
            var worst = -1f;
            var at = -1;
            for (var i = from + 1; i < to; i++)
            {
                var px = points[i].X - a.X;
                var py = points[i].Y - a.Y;
                var t = length == 0 ? 0 : Math.Clamp(((px * dx) + (py * dy)) / length, 0f, 1f);
                var ex = px - (t * dx);
                var ey = py - (t * dy);
                var d = (ex * ex) + (ey * ey);
                if (d > worst) { (worst, at) = (d, i); }
            }

            if (worst <= limit) { continue; }
            keep[at] = true;
            stack.Push((from, at));
            stack.Push((at, to));
        }

        var kept = new List<PointF>();
        for (var i = 0; i < n; i++) { if (keep[i]) { kept.Add(points[i]); } }
        return kept.ToArray();
    }

    /// <summary>Hucre koordinatlarindaki cizgiyi donusumle cizer; pencereden edge pikselden uzak kalan parcalar cizilmiyor.</summary>
    internal static void Draw(Graphics g, Pen pen, PointF[] cells, Matrix transform, Size window, int edge)
    {
        if (cells.Length < 2) { return; }
        if (buffer is null || buffer.Length < cells.Length) { buffer = new PointF[Math.Max(256, cells.Length * 2)]; }

        var e = transform.Elements;
        var used = 0;
        var last = Place(cells[0], e);
        for (var i = 1; i < cells.Length; i++)
        {
            var next = Place(cells[i], e);
            var hidden = (last.X < -edge && next.X < -edge) || (last.Y < -edge && next.Y < -edge) ||
                         (last.X > window.Width + edge && next.X > window.Width + edge) ||
                         (last.Y > window.Height + edge && next.Y > window.Height + edge);
            if (!hidden)
            {
                if (used == 0) { buffer[used++] = last; }
                buffer[used++] = next;
            }
            else if (used > 0)
            {
                g.DrawLines(pen, buffer.AsSpan(0, used));
                used = 0;
            }

            last = next;
        }

        if (used > 1) { g.DrawLines(pen, buffer.AsSpan(0, used)); }
    }

    private static PointF Place(PointF p, float[] e) =>
        new((p.X * e[0]) + (p.Y * e[2]) + e[4], (p.X * e[1]) + (p.Y * e[3]) + e[5]);
}
