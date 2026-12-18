using System.Drawing.Drawing2D;

namespace Poe2Map;

/// <summary>
///     Atlasta ekran disinda kalan aranan haritalara kenarda yon oku (14.12.2026, kullanici: "atlasta aradigim map i
///     uzakta olsa bile bir yon tusuyla nerede oldugunu tarif etsin. atlas buyudukce bulmasi zorlasiyor").
///     Oklar: hedefler (rota renginde, hepsi); arama varken aramaya uyanlar (beyaz), arama yokken uyari kutusundaki
///     adlara uyanlar (sari). Bu ikisinden ekran ortasina en yakin MaxPointers tanesi, adin yaninda kac harita
///     uzakta oldugu ile. Ekrandaki uyari haritalari sari halkayla isaretleniyor (OverlayForm.Atlas.cs).
///     Etiketler okun kuyrugunda, ekranin icine dogru; ust uste binmesinler diye kaydiriliyor.
/// </summary>
internal sealed partial class OverlayForm
{
    private const int MaxPointers = 6;
    private const float PointerInset = 80f;
    private const float PointerLength = 50f;

    private static readonly Color SearchPointerColor = Color.White;
    private static readonly Color AlertPointerColor = Color.FromArgb(255, 225, 0);
    private static readonly Dictionary<int, Pen> PointerPens = new();

    private readonly record struct AtlasPointer(PointF At, string Label, Color Color, float Distance);

    private static float PointerDistance(Size size, PointF at)
    {
        var dx = at.X - (size.Width / 2f);
        var dy = at.Y - (size.Height / 2f);
        return MathF.Sqrt((dx * dx) + (dy * dy));
    }

    /// <summary>Ekrandaki aranan haritanin cevresine ikinci, kalin halka.</summary>
    private static void MarkAtlasNode(Graphics g, PointF at, float radius, Color color)
    {
        var r = radius * 1.6f;
        g.DrawEllipse(AtlasPen(color, 3f), at.X - r, at.Y - r, r * 2, r * 2);
    }

    /// <summary>Aramaya ya da uyari adlarina uyup ekran disinda kalanlardan en yakin MaxPointers tanesine ok.</summary>
    private void AddSoughtPointers(
        Size size, List<(AtlasReader.Node Node, PointF At)> sought, (int, int)[] targets,
        Dictionary<(int, int), (int, int)> tree, bool search, List<AtlasPointer> pointers)
    {
        if (sought.Count == 0) { return; }

        var color = search ? SearchPointerColor : AlertPointerColor;
        var nearest = sought
            .Where(s => Array.IndexOf(targets, (s.Node.X, s.Node.Y)) < 0) // hedefin kendi oku var
            .Select(s => (s.Node, s.At, Distance: PointerDistance(size, s.At)))
            .OrderBy(s => s.Distance)
            .Take(MaxPointers);
        foreach (var (node, at, distance) in nearest)
        {
            var route = AtlasModel.Route(tree, (node.X, node.Y));
            var how = route.Count switch
            {
                0 => "",
                1 => " (can be entered now)",
                _ => $" ({route.Count - 1} maps away)",
            };
            pointers.Add(new AtlasPointer(at, this.NodeLabel(node) + how, color, distance));
        }
    }

    /// <summary>Once butun oklar, sonra etiketler (en yakin hedefin etiketi en iyi yeri alir).</summary>
    private static void PaintAtlasPointers(Graphics g, Size size, List<AtlasPointer> pointers, List<RectangleF> taken)
    {
        if (pointers.Count == 0) { return; }

        pointers.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        // Cok hedefte (ornegin 30 rota) kenar oklarinin yazilari ekranin ortasina kadar kaymasin: en yakin 12'si.
        if (pointers.Count > 12) { pointers.RemoveRange(12, pointers.Count - 12); }
        var tails = new (PointF Tail, PointF Dir)[pointers.Count];
        for (var i = 0; i < pointers.Count; i++)
        {
            var (tip, dir) = PointerTip(size, pointers[i].At);
            var tail = new PointF(tip.X - (dir.X * PointerLength), tip.Y - (dir.Y * PointerLength));
            g.DrawLine(PointerPen(pointers[i].Color), tail, tip);
            tails[i] = (tail, dir);
        }

        for (var i = 0; i < pointers.Count; i++)
        {
            var (tail, dir) = tails[i];
            var text = AtlasTextSize(g, pointers[i].Label);
            // Yazinin merkezi kuyruktan ok yonunun tersine, kuyruga en yakin yerde: kutu kuyruktan yatayda ya da dikeyde
            // (hangisi once yetiyorsa) 4 piksel ayrilinca durur. Ok ve govdesi kutunun obur tarafinda kalir.
            var reachX = Math.Abs(dir.X) > 1e-3f ? ((text.Width / 2f) + 4f) / Math.Abs(dir.X) : float.MaxValue;
            var reachY = Math.Abs(dir.Y) > 1e-3f ? ((text.Height / 2f) + 4f) / Math.Abs(dir.Y) : float.MaxValue;
            var reach = Math.Min(reachX, reachY);
            var box = new RectangleF(
                tail.X - (dir.X * reach) - (text.Width / 2f), tail.Y - (dir.Y * reach) - (text.Height / 2f), text.Width, text.Height);
            // alttaki ok yukari, ustteki asagi: yazi hep ekranin icine dogru kayar
            box = LootLabelLayout.Slide(box, taken, up: dir.Y > 0);
            taken.Add(box);
            DrawAtlasText(g, pointers[i].Label, pointers[i].Color, box.X + (box.Width / 2f), box.Y);
        }
    }

    /// <summary>Ekran disindaki noktaya isaret eden okun ucu (kenardan PointerInset iceride) ve birim yonu.</summary>
    private static (PointF Tip, PointF Dir) PointerTip(Size size, PointF at)
    {
        var center = new PointF(size.Width / 2f, size.Height / 2f);
        var dx = at.X - center.X;
        var dy = at.Y - center.Y;
        var scale = Math.Min(
            (center.X - PointerInset) / Math.Max(1f, Math.Abs(dx)), (center.Y - PointerInset) / Math.Max(1f, Math.Abs(dy)));
        var length = Math.Max(1f, MathF.Sqrt((dx * dx) + (dy * dy)));
        return (new PointF(center.X + (dx * scale), center.Y + (dy * scale)), new PointF(dx / length, dy / length));
    }

    private static Pen PointerPen(Color color)
    {
        if (!PointerPens.TryGetValue(color.ToArgb(), out var pen))
        {
            pen = new Pen(color, 6f) { CustomEndCap = new AdjustableArrowCap(4, 4) };
            PointerPens[color.ToArgb()] = pen;
        }

        return pen;
    }
}
