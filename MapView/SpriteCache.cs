using System.Drawing.Imaging;
using System.Drawing.Text;

namespace Poe2Map;

/// <summary>
///     Her karede yeniden cizilen kucuk seylerin hazir goruntuleri (24.12.2026): koyu zeminli yazilar ve halkalar. GDI+ bir
///     yaziyi ~12, hazir goruntuyu ~3 mikrosaniyede basiyor; atlasta ekranda yuzden cok etiket olabiliyor.
///
///     Cagiran Graphics'te InterpolationMode = NearestNeighbor ve PixelOffsetMode = Half olmali (birebir kopya). Yalnizca
///     arayuz is parcacigindan.
/// </summary>
internal static class SpriteCache
{
    private const int MaxSprites = 800;

    private static readonly Color Back = Color.FromArgb(20, 20, 20);
    private static readonly Dictionary<Font, Dictionary<string, SizeF>> Sizes = new(ReferenceEqualityComparer.Instance);
    private static readonly Dictionary<Font, Dictionary<(string Text, int Color), Bitmap>> Labels = new(ReferenceEqualityComparer.Instance);
    private static readonly Dictionary<(int Color, float Width, float Radius), Bitmap> Rings = new();
    private static int count;

    internal static SizeF LabelSize(Graphics g, string text, Font font)
    {
        if (!Sizes.TryGetValue(font, out var known)) { Sizes[font] = known = new Dictionary<string, SizeF>(StringComparer.Ordinal); }
        if (!known.TryGetValue(text, out var size))
        {
            if (known.Count > 4096) { known.Clear(); }
            size = g.MeasureString(text, font);
            known[text] = size;
        }

        return size;
    }

    /// <summary>Koyu zeminli yazi, sol ust kosesi (x, y); zeminin boyu LabelSize.</summary>
    internal static void Label(Graphics g, string text, Font font, Color color, float x, float y)
    {
        if (!Labels.TryGetValue(font, out var known)) { Labels[font] = known = new Dictionary<(string, int), Bitmap>(); }
        if (!known.TryGetValue((text, color.ToArgb()), out var image))
        {
            MakeRoom();
            var size = Size.Ceiling(LabelSize(g, text, font));
            image = new Bitmap(Math.Max(1, size.Width), Math.Max(1, size.Height), PixelFormat.Format32bppPArgb);
            using var q = Graphics.FromImage(image);
            using var brush = new SolidBrush(color);
            q.Clear(Back);
            q.TextRenderingHint = TextRenderingHint.SingleBitPerPixelGridFit;
            q.DrawString(text, font, brush, 0, 0);
            known[(text, color.ToArgb())] = image;
        }

        Put(g, image, x, y);
    }

    /// <summary>Ici bos halka, merkezi (x, y).</summary>
    internal static void Ring(Graphics g, Color color, float width, float x, float y, float radius)
    {
        var key = (color.ToArgb(), width, radius);
        if (!Rings.TryGetValue(key, out var image))
        {
            MakeRoom();
            var half = (int)MathF.Ceiling(radius + width) + 1;
            image = new Bitmap(half * 2, half * 2, PixelFormat.Format32bppPArgb);
            using var q = Graphics.FromImage(image);
            using var pen = new Pen(color, width);
            q.DrawEllipse(pen, half - radius, half - radius, radius * 2, radius * 2);
            Rings[key] = image;
        }

        Put(g, image, x - (image.Width / 2f), y - (image.Height / 2f));
    }

    private static void Put(Graphics g, Bitmap image, float x, float y) =>
        g.DrawImage(image, new Rectangle((int)MathF.Round(x), (int)MathF.Round(y), image.Width, image.Height),
            0, 0, image.Width, image.Height, GraphicsUnit.Pixel);

    private static void MakeRoom()
    {
        if (++count <= MaxSprites) { return; }

        foreach (var image in Labels.Values.SelectMany(l => l.Values).Concat(Rings.Values)) { image.Dispose(); }
        Labels.Clear();
        Rings.Clear();
        count = 1;
    }
}
