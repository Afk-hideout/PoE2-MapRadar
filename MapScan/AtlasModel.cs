using System.Globalization;

namespace Poe2Map;

/// <summary>
///     Oturum boyunca gorulen atlas. Oyun atlasin sadece bakilan cevresini kuruyor; gezdikce
///     gorulen dugum ve baglantilar burada birikiyor ki arama ve rota onlari da kapsasin.
///     Dugumun kimligi izgara hucresi (cocuk sirasi acilistan acilisa degisiyor).
/// </summary>
internal sealed class AtlasModel
{
    private readonly object gate = new();
    private readonly Dictionary<(int, int), AtlasReader.Node> nodes = new();
    private readonly Dictionary<(int, int), HashSet<(int, int)>> links = new();

    /// <summary>
    ///     Haritanin atlas duzlemindeki yeri (radarin kendi sabit cercevesinde). Oyun 15.12.2026'dan beri yalnizca
    ///     bakilan cevreyi yukluyor; bir kez yuklenip konumu gorulen harita uzaga dusunce de buradan bulunuyor
    ///     (OverlayForm.AtlasWorld.cs).
    /// </summary>
    private readonly Dictionary<(int, int), (float X, float Y)> world = new();

    internal int Count { get { lock (this.gate) { return this.nodes.Count; } } }

    private bool dirty;
    private DateTime nextSave = DateTime.MinValue;

    /// <summary>
    ///     Gorulen atlas diske de yaziliyor; yoksa radar her yeniden acildiginda arama sadece o an
    ///     bakilan cevreyi buluyordu. Satirlar: N x y biome durum kimlik ad [dunyaX dunyaY] / E x1 y1 x2 y2 (sekmeli).
    /// </summary>
    internal void Load(string path)
    {
        if (!File.Exists(path)) { return; }
        var seen = new List<AtlasReader.Node>();
        var edges = new List<AtlasReader.Edge>();
        var placed = new List<((int, int) Cell, float X, float Y)>();
        foreach (var line in File.ReadAllLines(path))
        {
            var p = line.Split('\t');
            if (p.Length is 7 or 9 && p[0] == "N" && int.TryParse(p[1], out var x) && int.TryParse(p[2], out var y) &&
                byte.TryParse(p[3], out var biome) && byte.TryParse(p[4], out var status))
            {
                seen.Add(new AtlasReader.Node(0, x, y, p[5], p[6], biome, status));
                if (p.Length == 9 &&
                    float.TryParse(p[7], NumberStyles.Float, CultureInfo.InvariantCulture, out var wx) &&
                    float.TryParse(p[8], NumberStyles.Float, CultureInfo.InvariantCulture, out var wy))
                {
                    placed.Add(((x, y), wx, wy));
                }
            }
            else if (p.Length == 5 && p[0] == "E" && int.TryParse(p[1], out var x1) && int.TryParse(p[2], out var y1) &&
                     int.TryParse(p[3], out var x2) && int.TryParse(p[4], out var y2))
            {
                edges.Add(new AtlasReader.Edge(x1, y1, x2, y2));
            }
        }

        this.Merge(seen, edges);
        lock (this.gate)
        {
            foreach (var (cell, wx, wy) in placed) { this.world[cell] = (wx, wy); }
        }

        this.dirty = false;
    }

    /// <summary>Degisiklik varsa en fazla on saniyede bir yazar.</summary>
    internal void Save(string path)
    {
        List<string> lines;
        lock (this.gate)
        {
            if (!this.dirty || DateTime.UtcNow < this.nextSave) { return; }
            this.dirty = false;
            this.nextSave = DateTime.UtcNow.AddSeconds(10);
            lines = this.nodes.Values
                .Select(n => $"N\t{n.X}\t{n.Y}\t{n.Biome}\t{n.Status}\t{n.Id}\t{n.Name}" + this.WorldColumns((n.X, n.Y)))
                .Concat(this.links.SelectMany(l => l.Value.Select(to => $"E\t{l.Key.Item1}\t{l.Key.Item2}\t{to.Item1}\t{to.Item2}")))
                .ToList();
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllLines(path, lines);
    }

    internal void Merge(List<AtlasReader.Node> seen, List<AtlasReader.Edge> edges)
    {
        lock (this.gate)
        {
            // Baska karakter / lig: ayni hucrede baska harita. Eski hafizayi at.
            var again = 0;
            var changed = 0;
            foreach (var n in seen)
            {
                if (!this.nodes.TryGetValue((n.X, n.Y), out var old)) { continue; }
                again++;
                if (old.Id != n.Id) { changed++; }
            }

            if (again >= 20 && changed * 20 >= again)
            {
                this.nodes.Clear();
                this.links.Clear();
                this.world.Clear();
            }

            foreach (var n in seen)
            {
                var cell = (n.X, n.Y);
                if (!this.nodes.TryGetValue(cell, out var old) || old.Status != n.Status || old.Id != n.Id) { this.dirty = true; }
                this.nodes[cell] = n;
            }

            foreach (var e in edges)
            {
                this.Link((e.X1, e.Y1), (e.X2, e.Y2));
                this.Link((e.X2, e.Y2), (e.X1, e.Y1));
            }
        }
    }

    private string WorldColumns((int, int) cell) =>
        this.world.TryGetValue(cell, out var w)
            ? string.Create(CultureInfo.InvariantCulture, $"\t{w.X:0.#}\t{w.Y:0.#}")
            : "";

    internal int WorldCount { get { lock (this.gate) { return this.world.Count; } } }

    internal bool TryWorld((int, int) cell, out (float X, float Y) at)
    {
        lock (this.gate) { return this.world.TryGetValue(cell, out at); }
    }

    /// <summary>Yalnizca yeri henuz bilinmeyen haritalari ekler (ilk olcum kalir).</summary>
    internal int AddWorld(List<((int, int) Cell, float X, float Y)> placed)
    {
        var added = 0;
        lock (this.gate)
        {
            foreach (var (cell, x, y) in placed)
            {
                if (!this.nodes.ContainsKey(cell) || !this.world.TryAdd(cell, (x, y))) { continue; }
                added++;
            }

            if (added > 0) { this.dirty = true; }
        }

        return added;
    }

    /// <summary>Yeri bilinen haritalarin kopyasi (izgara -> duzlem yedek tahmini icin).</summary>
    internal List<((int, int) Cell, float X, float Y)> WorldList()
    {
        lock (this.gate) { return this.world.Select(w => (w.Key, w.Value.X, w.Value.Y)).ToList(); }
    }

    private void Link((int, int) from, (int, int) to)
    {
        if (!this.links.TryGetValue(from, out var set)) { this.links[from] = set = new(); }
        set.Add(to);
    }

    internal string? NameOf((int, int) cell)
    {
        lock (this.gate) { return this.nodes.TryGetValue(cell, out var n) ? n.Name : null; }
    }

    /// <summary>Hucredeki harita bitirildi ya da basarisiz olundu mu (bilinmiyorsa false).</summary>
    internal bool IsDone((int, int) cell)
    {
        lock (this.gate) { return this.nodes.TryGetValue(cell, out var n) && (n.Completed || n.Failed); }
    }

    internal List<AtlasReader.Node> All()
    {
        lock (this.gate) { return this.nodes.Values.ToList(); }
    }

    internal static bool Matches(AtlasReader.Node node, string query) =>
        query.Length > 0 && !node.Failed &&
        (node.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
         AtlasLayout.BiomeName(node.Biome).Contains(query, StringComparison.OrdinalIgnoreCase));

    /// <summary>Erisilebilir ve henuz oynanmamis: rotanin baslayabilecegi yer.</summary>
    private static bool Playable(AtlasReader.Node n) => (n.Status & 0x03) == 1;

    /// <summary>
    ///     Oynanabilir butun haritalardan genislik oncelikli arama. Her hucre icin bir onceki
    ///     adimi verir; baslangiclarin oncekisi kendisidir. Tamamlanmis ve basarisiz haritadan gecilmiyor.
    /// </summary>
    internal Dictionary<(int, int), (int, int)> Tree()
    {
        lock (this.gate)
        {
            var from = new Dictionary<(int, int), (int, int)>();
            var queue = new Queue<(int, int)>();
            foreach (var (cell, n) in this.nodes)
            {
                if (Playable(n)) { from[cell] = cell; queue.Enqueue(cell); }
            }

            while (queue.Count > 0)
            {
                var cell = queue.Dequeue();
                if (!this.links.TryGetValue(cell, out var next)) { continue; }
                foreach (var to in next)
                {
                    if (from.ContainsKey(to) || !this.nodes.TryGetValue(to, out var n) || n.Completed || n.Failed) { continue; }
                    from[to] = cell;
                    queue.Enqueue(to);
                }
            }

            return from;
        }
    }

    /// <summary>[oynanacak ilk harita, ..., hedef]; yol yoksa bos. Hedeften onceki harita sayisi = Count - 1.</summary>
    internal static List<(int, int)> Route(Dictionary<(int, int), (int, int)> tree, (int, int) target)
    {
        var route = new List<(int, int)>();
        if (!tree.ContainsKey(target)) { return route; }

        var cell = target;
        route.Add(cell);
        while (tree[cell] != cell && route.Count < 10000)
        {
            cell = tree[cell];
            route.Add(cell);
        }

        route.Reverse();
        return route;
    }
}
