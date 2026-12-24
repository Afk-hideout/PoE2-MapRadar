using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace Poe2Map;

/// <summary>
///     Yeni ekrana basma yolunda zemin (24.12.2026): kare karolar halinde.
///
///     Harita kaydikca yalnizca pencereye yeni giren karolar ciziliyor ve bir kez yukleniyor; eskiden butun zemin (pencerenin
///     iki katindan buyuk tek goruntu) kenar payi her doldugunda bastan cizilip yukleniyordu ve overlay 50-90 ms takiliyordu.
///     Karolar "harita pikseli" izgarasinda duruyor: hucre -> piksel donusumunun otelemesiz hali. Pencerenin o izgaradaki
///     yeri tam sayi (Origin), kaydirmak icin yalnizca butun karolarin ustundeki kabin yeri degisiyor.
///
///     Icinde duvar olmayan karo icin ekran kartinda yer ayrilmiyor.
/// </summary>
internal sealed unsafe partial class OverlayForm
{
    private const int TileSize = 384;

    /// <summary>Bir adimda en cok bu kadar karo onceden (pencereye girmeden) hazirlaniyor.</summary>
    private const int TilesAhead = 1;

    private readonly Dictionary<(int X, int Y), CompositionPresenter.Layer?> tiles = new();
    private readonly Stack<CompositionPresenter.Layer> spareTiles = new();
    private readonly List<(int X, int Y)> wantedTiles = new();
    private readonly List<IntPtr> tileBuffers = new();
    private CompositionPresenter? tilesOf;
    private TerrainImage? tilesFor;
    private (float A, float B, float C, float D) tilesScale;

    /// <summary>Pencerenin sol ust kosesinin harita pikseli izgarasindaki yeri.</summary>
    private static Point TileOrigin(Matrix m)
    {
        var e = m.Elements;
        return new Point(-(int)MathF.Round(e[4]), -(int)MathF.Round(e[5]));
    }

    /// <summary>Karolar bu harita ve bu olcek icin mi hazir? Degilse kaydirmak yetmez.</summary>
    private bool TilesFit(Matrix m)
    {
        var e = m.Elements;
        return ReferenceEquals(this.tilesFor, this.terrain) && this.tilesScale == (e[0], e[1], e[2], e[3]) && ReferenceEquals(this.tilesOf, this.composer);
    }

    /// <summary>Penceredeki eksik karolari cizip yukler, uzakta kalanlari geri alir, kabi yerine koyar. Commit cagirana ait.</summary>
    private bool PlaceTiles(CompositionPresenter c, Matrix m)
    {
        if (this.terrain is not { } image) { return false; }

        var changed = false;
        if (!this.TilesFit(m))
        {
            var e = m.Elements;
            this.ForgetTiles(c);
            this.tilesOf = c;
            this.tilesFor = image;
            this.tilesScale = (e[0], e[1], e[2], e[3]);
            changed = true;
        }

        var origin = TileOrigin(m);
        var size = this.ClientSize;
        int left = Floor(origin.X), top = Floor(origin.Y), right = Floor(origin.X + size.Width - 1), bottom = Floor(origin.Y + size.Height - 1);

        this.wantedTiles.Clear();
        for (var y = top; y <= bottom; y++)
        {
            for (var x = left; x <= right; x++)
            {
                if (!this.tiles.ContainsKey((x, y))) { this.wantedTiles.Add((x, y)); }
            }
        }

        // Pencere tamamsa siradaki komsu karolar: yururken kenara gelince hazir olsunlar.
        if (this.wantedTiles.Count == 0) { this.WantNeighbours(left, top, right, bottom); }

        if (this.wantedTiles.Count > 0)
        {
            this.Recycle(c, left, top, right, bottom);
            this.MakeTiles(c, image, m);
            changed = true;
        }

        return c.Move(c.Terrain, -origin.X, -origin.Y) | changed;
    }

    private void WantNeighbours(int left, int top, int right, int bottom)
    {
        for (var y = top - 1; y <= bottom + 1; y++)
        {
            for (var x = left - 1; x <= right + 1; x++)
            {
                if (this.tiles.ContainsKey((x, y))) { continue; }
                this.wantedTiles.Add((x, y));
                if (this.wantedTiles.Count >= TilesAhead) { return; }
            }
        }
    }

    /// <summary>Pencereden bir karodan uzaktaki karolarin yeri yenilerine veriliyor (komsu halka elde kaliyor).</summary>
    private void Recycle(CompositionPresenter c, int left, int top, int right, int bottom)
    {
        foreach (var key in this.tiles.Keys.Where(k => k.X < left - 1 || k.X > right + 1 || k.Y < top - 1 || k.Y > bottom + 1).ToList())
        {
            if (this.tiles[key] is { } layer)
            {
                c.Show(layer, false);
                this.spareTiles.Push(layer);
            }

            this.tiles.Remove(key);
        }
    }

    private void MakeTiles(CompositionPresenter c, TerrainImage image, Matrix m)
    {
        var t = PaintProfile.Now;
        var e = m.Elements;
        const int Batch = 8;
        while (this.tileBuffers.Count < Math.Min(Batch, this.wantedTiles.Count))
        {
            this.tileBuffers.Add((IntPtr)NativeMemory.AlignedAlloc(TileSize * TileSize * 4, 64));
        }

        var filled = new bool[Batch];
        for (var from = 0; from < this.wantedTiles.Count; from += Batch)
        {
            var count = Math.Min(Batch, this.wantedTiles.Count - from);
            if (count == 1) { filled[0] = Draw(0); }
            else { Parallel.For(0, count, i => filled[i] = Draw(i)); }

            for (var i = 0; i < count; i++)
            {
                var key = this.wantedTiles[from + i];
                if (!filled[i])
                {
                    this.tiles[key] = null;
                    continue;
                }

                var layer = this.spareTiles.Count > 0 ? this.spareTiles.Pop() : c.NewLayer(c.Terrain);
                if (layer is null) { continue; }
                var whole = new Size(TileSize, TileSize);
                c.Upload(layer, this.tileBuffers[i], TileSize * 4, whole, new Rectangle(Point.Empty, whole));
                c.Move(layer, key.X * TileSize, key.Y * TileSize);
                c.Show(layer, true);
                this.tiles[key] = layer;
            }

            bool Draw(int i)
            {
                var key = this.wantedTiles[from + i];
                return DrawTerrainPart(image, (int*)this.tileBuffers[i], TileSize, TileSize, key.X * TileSize, key.Y * TileSize, e[0], e[1], e[2], e[3]);
            }
        }

        this.Profile.Add(PaintProfile.CacheBuild, t);
    }

    /// <summary>Harita pikseli izgarasinin (left, top)'tan baslayan parcasini cizer. false: icinde cizgi yok.</summary>
    private static bool DrawTerrainPart(TerrainImage image, int* bits, int width, int height, int left, int top, float a, float b, float c, float d)
    {
        // Hucre -> piksel [a c; b d]; tersiyle her pikselin merkezinden hucreye.
        var det = ((double)a * d) - ((double)c * b);
        if (Math.Abs(det) < 1e-9) { return false; }

        double ia = d / det, ic = -c / det, ib = -b / det, id = a / det;
        var any = 0;
        fixed (byte* index = image.Index)
        fixed (int* palette = image.Palette)
        {
            for (var v = 0; v < height; v++)
            {
                var px = left + 0.5;
                var py = top + v + 0.5;
                var x = (ia * px) + (ic * py);
                var y = (ib * px) + (id * py);
                var row = bits + (v * width);
                for (var u = 0; u < width; u++)
                {
                    var color = x >= 0 && y >= 0 && x < image.Width && y < image.Height ? palette[index[((long)(int)y * image.Width) + (int)x]] : 0;
                    row[u] = color;
                    any |= color;
                    x += ia;
                    y += ib;
                }
            }
        }

        return any != 0;
    }

    private static int Floor(int pixel) => pixel >= 0 ? pixel / TileSize : -((-pixel + TileSize - 1) / TileSize);

    /// <summary>Butun karolar bosa cikar (harita ya da olcek degisti). Aygit degistiyse eskileri onunla birlikte gitti.</summary>
    private void ForgetTiles(CompositionPresenter c)
    {
        if (!ReferenceEquals(this.tilesOf, c)) { this.spareTiles.Clear(); }
        else
        {
            foreach (var layer in this.tiles.Values)
            {
                if (layer is null) { continue; }
                c.Show(layer, false);
                this.spareTiles.Push(layer);
            }
        }

        this.tiles.Clear();
    }

    private void FreeTiles()
    {
        this.tiles.Clear();
        this.spareTiles.Clear();
        this.tilesOf = null;
        foreach (var buffer in this.tileBuffers) { NativeMemory.AlignedFree((void*)buffer); }
        this.tileBuffers.Clear();
    }
}
