using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Poe2Map;

/// <summary>MapScan atlas: atlas ofsetlerini canli oyunda sinar.</summary>
internal static class AtlasCommand
{
    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr window, out Rect rect);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { internal int Left, Top, Right, Bottom; }

    internal static int Run()
    {
        var game = Native.FindGame();
        if (game == null) { Console.Error.WriteLine("Oyun sureci bulunamadi."); return 1; }
        var handle = Native.OpenProcess(Native.ProcessQueryInformation | Native.ProcessVmRead, false, game.Id);
        if (handle == IntPtr.Zero) { Console.Error.WriteLine("OpenProcess basarisiz."); return 1; }

        try
        {
            var map = UiFinder.FindLargeMap(handle, Console.WriteLine, requireVisible: false);
            if (map is not { } m) { Console.Error.WriteLine("UI ogesi bulunamadi."); return 1; }

            var sw = Stopwatch.StartNew();
            var panel = AtlasReader.FindPanel(handle, m.Address);
            Console.WriteLine($"atlas paneli: 0x{panel:X}  ({sw.ElapsedMilliseconds} ms)");
            if (panel == 0) { Console.Error.WriteLine("Panel yok - oyunda atlasi bir kez ac."); return 1; }

            sw.Restart();
            var edges = AtlasReader.ReadEdges(handle, panel);
            var nodes = AtlasReader.ReadNodes(handle, panel, new());
            Console.WriteLine($"cocuk {AtlasReader.Children(handle, panel).Count}, dugum {nodes.Count}, " +
                              $"baglanti {edges.Count}  ({sw.ElapsedMilliseconds} ms)");

            var cells = nodes.Select(n => (n.X, n.Y)).ToHashSet();
            var joined = edges.Count(e => cells.Contains((e.X1, e.Y1)) && cells.Contains((e.X2, e.Y2)));
            Console.WriteLine($"farkli hucre {cells.Count}, iki ucu da dugum olan baglanti {joined}");

            foreach (var g in nodes.GroupBy(n => n.Biome).OrderBy(g => g.Key))
            {
                Console.WriteLine($"  biome {g.Key,2} {AtlasLayout.BiomeName(g.Key),-13} {g.Count(),5}  " +
                                  string.Join(", ", g.Select(n => n.Name).Distinct().Take(4)));
            }

            Console.WriteLine($"erisilebilir {nodes.Count(n => n.Accessible && !n.Completed)}, " +
                              $"tamamlanan {nodes.Count(n => n.Completed)}");

            var model = new AtlasModel();
            model.Merge(nodes, edges);
            var tree = model.Tree();
            var far = nodes.Select(n => (n, r: AtlasModel.Route(tree, (n.X, n.Y)))).OrderByDescending(t => t.r.Count).FirstOrDefault();
            Console.WriteLine($"yolu bilinen {tree.Count} hucre; en uzak {far.n.Name} [{far.n.X},{far.n.Y}]: {far.r.Count} harita");

            GetClientRect(game.MainWindowHandle, out var rect);
            var projector = UiFinder.ChildProjector(handle, panel, rect.Right, rect.Bottom);
            Console.WriteLine($"pencere {rect.Right}x{rect.Bottom}, atlas acik: {projector?.Visible}");
            if (projector is { } p)
            {
                var placed = nodes
                    .Select(n => (n, c: p.Center(handle, n.Element)))
                    .Where(t => t.c is { } c && c.X >= 0 && c.Y >= 0 && c.X < rect.Right && c.Y < rect.Bottom)
                    .ToList();
                Console.WriteLine($"ekranin icinde kalan dugum: {placed.Count}");
                foreach (var (n, c) in placed.Take(8))
                {
                    Console.WriteLine($"  ({c!.Value.X,6:F0},{c.Value.Y,6:F0}) {n.Name}  [{n.X},{n.Y}] durum {n.Status}");
                }
            }

            return 0;
        }
        finally
        {
            Native.CloseHandle(handle);
        }
    }
}
