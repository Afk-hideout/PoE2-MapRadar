using System.Text;

namespace Poe2Map;

/// <summary>
///     Atlas ekranini bellekten okur. Panel modul imzasi ya da cocuk sirasiyla degil,
///     YAPISIYLA bulunuyor: bilinen herhangi bir UI ogesinden koke cikilip agac taraniyor,
///     baglantilari kendi harita cocuklarini birlestiren oge paneldir.
/// </summary>
internal static class AtlasReader
{
    internal readonly record struct Node(
        ulong Element, int X, int Y, string Id, string Name, byte Biome, byte Status)
    {
        internal bool Accessible => (this.Status & 0x01) != 0;
        internal bool Completed => (this.Status & 0x03) == 0x03;

        /// <summary>Girilip basarisiz olunan harita: bir daha girilemiyor.</summary>
        internal bool Failed => (this.Status & 0x03) == 0x02;
    }

    internal readonly record struct Edge(int X1, int Y1, int X2, int Y2);

    // Siradan arayuz ogesinin cocuk siniri (bozuk vektoru elemek icin). Atlas panelinde sinir yok (yalniz TryVector'in
    // 4 MB'i): panel 18.12.2026 08:50 civari 13.206 cocuga cikti, eski 10.000 siniri yuzunden bos sanildi ve atlas
    // cizimi saatlerce durdu. Atlas oyuncu ilerledikce buyuyor; panelle ilgili hicbir sayim atlasin boyutuna bagli
    // bir sinirla kesilmemeli.
    private const int MaxChildren = 60000;
    private const int MaxVisited = 200000;

    /// <summary>Baglanti vektorunun panelde bulundugu yer: AtlasLayout.Edges, yama kaydirdiysa FindPanel'in buldugu.</summary>
    private static int edgesAt = AtlasLayout.Edges;

    internal static int EdgesOffset => Volatile.Read(ref edgesAt);

    internal static ulong FindPanel(IntPtr handle, ulong anyElement)
    {
        // koke cik
        var root = anyElement;
        for (var i = 0; i < 64; i++)
        {
            if (UiFinder.Reread(handle, root) is not { } e || e.ParentPtr == 0) { break; }
            root = e.ParentPtr;
        }

        if (root == 0) { return 0; }

        var queue = new Queue<(ulong Address, int Depth)>();
        var seen = new HashSet<ulong> { root };
        queue.Enqueue((root, 0));
        ulong best = 0;
        var bestCount = 0;
        var names = new Dictionary<ulong, (string Id, string Name)?>();
        var crowded = new List<ulong>();
        var at = EdgesOffset;

        while (queue.Count > 0 && seen.Count < MaxVisited)
        {
            var (address, depth) = queue.Dequeue();
            if (EdgeCount(handle, address, at) > 0) { Consider(address, at); }

            var children = Children(handle, address);
            if (children.Count >= 100) { crowded.Add(address); }
            if (depth >= 6) { continue; }
            foreach (var child in children)
            {
                if (seen.Add(child)) { queue.Enqueue((child, depth + 1)); }
            }
        }

        // Yama baglanti vektorunu kaydirdiysa (15.12.2026: 0x5E8 -> 0x5F0) kalabalik ogelerde komsu yerler deneniyor.
        if (best == 0)
        {
            foreach (var candidate in AtlasLayout.EdgeCandidates)
            {
                if (candidate == at) { continue; }
                foreach (var address in crowded)
                {
                    if (EdgeCount(handle, address, candidate) > 0 && Consider(address, candidate))
                    {
                        Volatile.Write(ref edgesAt, candidate);
                    }
                }

                if (best != 0) { break; }
            }
        }

        return best;

        bool Consider(ulong address, int offset)
        {
            var joined = JoinedEdges(handle, address, names, offset);
            // ekranda gorunen panel, gizli kalmis eskisinden once gelir
            if (joined > 0 && UiFinder.ChildProjector(handle, address, 1920, 1080) is { Visible: true })
            {
                joined += 1_000_000;
            }

            if (joined <= bestCount) { return false; }
            best = address;
            bestCount = joined;
            return true;
        }
    }

    /// <summary>
    ///     Atlas panelinin tanimi: baglantilarinin uclari KENDI harita cocuklarinin hucrelerine
    ///     denk geliyor. Iki ucu da oyle olan baglanti sayisi; onda dokuzdan azsa 0.
    /// </summary>
    private static int JoinedEdges(
        IntPtr handle, ulong panel, Dictionary<ulong, (string Id, string Name)?> names, int offset)
    {
        var edges = ReadEdges(handle, panel, offset);
        if (edges.Count < 20) { return 0; }

        var cells = ReadNodes(handle, panel, names).Select(n => (n.X, n.Y)).ToHashSet();
        var joined = edges.Count(e => cells.Contains((e.X1, e.Y1)) && cells.Contains((e.X2, e.Y2)));
        return joined * 10 >= edges.Count * 9 ? joined : 0;
    }

    /// <summary>Paneldeki baglanti sayisi; vektor baglanti vektorune benzemiyorsa 0.</summary>
    internal static int EdgeCount(IntPtr handle, ulong panel) => EdgeCount(handle, panel, EdgesOffset);

    private static int EdgeCount(IntPtr handle, ulong panel, int offset)
    {
        if (!TryVector(handle, panel + (ulong)offset, out var first, out var bytes)) { return 0; }
        if (bytes % AtlasLayout.EdgeStride != 0) { return 0; }

        var count = bytes / AtlasLayout.EdgeStride;
        if (count < 20) { return 0; }

        var head = Read(handle, first, AtlasLayout.EdgeStride * 20);
        if (head is null) { return 0; }
        // Ucuz on eleme: iki uc farkli ve birbirine yakin. Kaydin ilk alani (bir numara) oturumdan
        // oturuma degisiyor, ona hic bakilmiyor. Asil sinav FindPanel'de: uclar panelin haritalari mi.
        for (var i = 0; i < 20; i++)
        {
            var at = i * AtlasLayout.EdgeStride;
            var x1 = BitConverter.ToInt32(head, at + 4);
            var y1 = BitConverter.ToInt32(head, at + 8);
            var x2 = BitConverter.ToInt32(head, at + 12);
            var y2 = BitConverter.ToInt32(head, at + 16);
            if (!InGrid(x1) || !InGrid(y1) || !InGrid(x2) || !InGrid(y2)) { return 0; }
            if ((x1 == x2 && y1 == y2) || Math.Abs(x1 - x2) > 40 || Math.Abs(y1 - y2) > 40) { return 0; }
        }

        return count;
    }

    internal static List<Edge> ReadEdges(IntPtr handle, ulong panel) => ReadEdges(handle, panel, EdgesOffset);

    private static List<Edge> ReadEdges(IntPtr handle, ulong panel, int offset)
    {
        var edges = new List<Edge>();
        var count = EdgeCount(handle, panel, offset);
        if (count == 0 || !TryVector(handle, panel + (ulong)offset, out var first, out _)) { return edges; }

        var data = Read(handle, first, count * AtlasLayout.EdgeStride);
        if (data is null) { return edges; }
        for (var i = 0; i < count; i++)
        {
            var at = i * AtlasLayout.EdgeStride;
            var edge = new Edge(
                BitConverter.ToInt32(data, at + 4), BitConverter.ToInt32(data, at + 8),
                BitConverter.ToInt32(data, at + 12), BitConverter.ToInt32(data, at + 16));
            if (InGrid(edge.X1) && InGrid(edge.Y1) && InGrid(edge.X2) && InGrid(edge.Y2))
            {
                edges.Add(edge);
            }
        }

        return edges;
    }

    /// <summary>Cocuk vektorunun basi ve boyu: degismediyse atlas dugum listesi yeniden okunmuyor.</summary>
    internal static (ulong First, int Bytes) ChildrenStamp(IntPtr handle, ulong element) =>
        TryVector(handle, element + AtlasLayout.Children, out var first, out var bytes) ? (first, bytes) : (0, 0);

    internal static IReadOnlyList<ulong> Children(IntPtr handle, ulong element, int max = MaxChildren)
    {
        if (!TryVector(handle, element + AtlasLayout.Children, out var first, out var bytes)) { return Array.Empty<ulong>(); }
        if (bytes % 8 != 0 || bytes / 8 > max) { return Array.Empty<ulong>(); }

        var data = Read(handle, first, bytes);
        if (data is null) { return Array.Empty<ulong>(); }

        var list = new ulong[bytes / 8];
        for (var i = 0; i < list.Length; i++) { list[i] = BitConverter.ToUInt64(data, i * 8); }
        return list;
    }

    /// <summary>
    ///     Panelin cocuklarindan harita dugumlerini okur. Dugum olmayan cocuk (gemi dugmesi,
    ///     susleme) adi okunamadigi icin kendiliginden eleniyor.
    /// </summary>
    internal static List<Node> ReadNodes(IntPtr handle, ulong panel, Dictionary<ulong, (string Id, string Name)?> names)
    {
        var nodes = new List<Node>();
        foreach (var element in Children(handle, panel, int.MaxValue))
        {
            var row = ReadPtr(handle, element + AtlasLayout.NameRow);
            if (row == 0) { continue; }
            if (!names.TryGetValue(row, out var named))
            {
                names[row] = named = ReadName(handle, row);
            }

            if (named is not { } n) { continue; }

            var block = Read(handle, element + AtlasLayout.GridX, 16);
            if (block is null) { continue; }
            var x = BitConverter.ToInt32(block, 0);
            var y = BitConverter.ToInt32(block, 4);
            if (!InGrid(x) || !InGrid(y)) { continue; }

            nodes.Add(new Node(element, x, y, n.Id, n.Name,
                block[AtlasLayout.Biome - AtlasLayout.GridX], block[AtlasLayout.Status - AtlasLayout.GridX]));
        }

        return nodes;
    }

    /// <summary>Ogenin su anki izgara yeri: havuzdaki oge baska haritaya gecmis olabilir.</summary>
    internal static (int X, int Y)? GridOf(IntPtr handle, ulong element)
    {
        var block = Read(handle, element + AtlasLayout.GridX, 8);
        if (block is null) { return null; }
        var x = BitConverter.ToInt32(block, 0);
        var y = BitConverter.ToInt32(block, 4);
        return InGrid(x) && InGrid(y) ? (x, y) : null;
    }

    // Math.Abs(int.MinValue) hata firlatiyor; rastgele bellekte cikabiliyor
    private static bool InGrid(int value) => value is >= -10000 and <= 10000;

    private static (string, string)? ReadName(IntPtr handle, ulong row)
    {
        var header = ReadPtr(handle, row);
        if (header == 0) { return null; }
        var id = ReadText(handle, ReadPtr(handle, header));
        var name = ReadText(handle, ReadPtr(handle, header + 8));
        return id is null || name is null || !id.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') ? null : (id, name);
    }

    private static string? ReadText(IntPtr handle, ulong address)
    {
        if (address == 0) { return null; }
        var data = Read(handle, address, 128) ?? Read(handle, address, 32);
        if (data is null) { return null; }

        var text = Encoding.Unicode.GetString(data);
        var end = text.IndexOf('\0');
        if (end >= 0) { text = text[..end]; }
        return text.Length is > 0 and <= 64 && !text.Any(char.IsControl) ? text : null;
    }

    private static bool TryVector(IntPtr handle, ulong at, out ulong first, out int bytes)
    {
        first = 0;
        bytes = 0;
        var data = Read(handle, at, 16);
        if (data is null) { return false; }

        first = BitConverter.ToUInt64(data, 0);
        var last = BitConverter.ToUInt64(data, 8);
        if (!IsPointer(first) || !IsPointer(last) || last <= first || last - first > 4_000_000) { return false; }
        bytes = (int)(last - first);
        return true;
    }

    private static bool IsPointer(ulong value) => value is > 0x10000 and < 0x7FFFFFFF0000UL;

    private static ulong ReadPtr(IntPtr handle, ulong address)
    {
        var data = Read(handle, address, 8);
        if (data is null) { return 0; }
        var value = BitConverter.ToUInt64(data, 0);
        return IsPointer(value) ? value : 0;
    }

    private static byte[]? Read(IntPtr handle, ulong address, int length)
    {
        var data = new byte[length];
        return Native.ReadProcessMemory(handle, (IntPtr)address, data, (IntPtr)length, out var got) &&
               (long)got == length
            ? data
            : null;
    }
}
