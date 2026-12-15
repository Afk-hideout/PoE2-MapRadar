namespace Poe2Map;

/// <summary>
///     Yerdeki esya etiketlerinin yerlesimi: yakin esyalarin etiketleri ust uste binmesin diye alt alta dizilir.
///     Ekranda en asagidaki esyadan baslanir. Etiket esyanin ustune konur; baska bir etikete ya da bir esya
///     karesine degiyorsa degmeyene kadar yukari kaydirilir. Ekranin ustunden tasarsa esyanin altina, asagi
///     dogru dizilir. Yerinden kayan etiket esyasina ince bir cizgiyle baglanir (LeaderEnd).
/// </summary>
internal static class LootLabelLayout
{
    private const float Gap = 1f;

    /// <summary>Esya karesinin yari boyu (kare 7x7) ve etiketle arasindaki bosluk.</summary>
    private const float Square = 4f;
    private const float Lift = 5f;

    /// <summary>
    ///     Her gorunen esyanin etiket kutusu (yazinin kendisi; cerceve payi disarida). Gorunmeyen esyada bos.
    ///     framed: izlenen esyanin etiketi 3 piksellik cerceveyle cizilir, yerlesimde o pay da sayilir.
    /// </summary>
    internal static RectangleF[] Place(PointF[] points, bool[] visible, SizeF[] sizes, bool[] framed)
    {
        var boxes = new RectangleF[points.Length];
        var taken = new List<RectangleF>(points.Length * 2);
        for (var i = 0; i < points.Length; i++)
        {
            if (visible[i])
            {
                taken.Add(new RectangleF(points[i].X - Square, points[i].Y - Square, (2 * Square) + 1, (2 * Square) + 1));
            }
        }

        var order = new List<int>(points.Length);
        for (var i = 0; i < points.Length; i++)
        {
            if (visible[i]) { order.Add(i); }
        }

        // Asagidaki esya once: etiketi esyasinin hemen ustunde kalir, ustteki esyalarinki onun ustune dizilir.
        order.Sort((a, b) =>
        {
            var c = points[b].Y.CompareTo(points[a].Y);
            if (c == 0) { c = points[a].X.CompareTo(points[b].X); }
            return c == 0 ? a.CompareTo(b) : c;
        });

        foreach (var i in order)
        {
            var p = points[i];
            var pad = framed[i] ? 3f : 0f;
            var w = sizes[i].Width + (2 * pad);
            var h = sizes[i].Height + (2 * pad);
            var box = Slide(new RectangleF(p.X - (w / 2f), p.Y - Lift - h, w, h), taken, up: true);
            if (box.Top < 0)
            {
                box = Slide(new RectangleF(p.X - (w / 2f), p.Y + Lift, w, h), taken, up: false);
            }

            taken.Add(box);
            boxes[i] = RectangleF.Inflate(box, -pad, -pad);
        }

        return boxes;
    }

    /// <summary>Etiket esyanin hemen ustunde (ya da altinda) degilse esyadan etikete cizilecek cizginin ucu.</summary>
    internal static PointF? LeaderEnd(PointF p, RectangleF box)
    {
        var x = Math.Clamp(p.X, box.Left, box.Right);
        var y = box.Bottom <= p.Y ? box.Bottom : box.Top;
        return Math.Abs(y - p.Y) > Lift + 5 || x != p.X ? new PointF(x, y) : null;
    }

    /// <summary>
    ///     Kutu, hicbir dolu yere degmeyene kadar yukari (ya da asagi) kayar; her adimda degdigi kutunun otesine.
    ///     Atlas oklarinin etiketleri de kullaniyor (OverlayForm.AtlasPointers.cs).
    /// </summary>
    internal static RectangleF Slide(RectangleF r, List<RectangleF> taken, bool up)
    {
        for (var guard = 0; guard <= taken.Count; guard++)
        {
            var hit = -1;
            for (var k = 0; k < taken.Count; k++)
            {
                if (taken[k].IntersectsWith(r)) { hit = k; break; }
            }

            if (hit < 0) { break; }
            r.Y = up ? taken[hit].Top - r.Height - Gap : taken[hit].Bottom + Gap;
        }

        return r;
    }
}
