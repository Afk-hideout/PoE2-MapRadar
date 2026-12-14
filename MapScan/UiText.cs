using System.Text;
using System.Text.RegularExpressions;

namespace Poe2Map;

/// <summary>
///     Arayuz agacinda yazisi bir kaliba uyan ogeleri bulur. Yazi ogesinde std::wstring +0x360'ta (06.12.2026 canli:
///     "Contaminated Ritual Altar" yerdeki sunak yazisi, ayni oge +0x490 ve +0x538'de de tutuyor).
///     Tek tek bakilacak kadar ucuz degil (binlerce oge); yalniz gerektiginde cagrilmali.
/// </summary>
internal static class UiText
{
    // 1.0'da 0x360'tan 0x358'e kaydi (2026-12-13 canli: butun arayuz taramasinda +0x358 isaretli ham yazi,
    // "Save <rgb(...)>{...} Points!"; +0x490 ve +0x538 isaretsiz hali; +0x360 artik bos, +0x310 yazi tipi adi "Fontin").
    internal const int TextOffset = 0x358;
    private const int Read = TextOffset + 0x20;

    internal static List<string> Find(IntPtr h, ulong anyElement, Regex pattern, int maxDepth = 8, int maxVisited = 80000)
    {
        var found = new List<string>();
        var root = anyElement;
        for (var i = 0; i < 64; i++)
        {
            if (UiFinder.Reread(h, root) is not { } e || e.ParentPtr == 0) { break; }
            root = e.ParentPtr;
        }

        var queue = new Queue<(ulong, int)>();
        var seen = new HashSet<ulong> { root };
        queue.Enqueue((root, 0));
        var buf = new byte[Read];
        while (queue.Count > 0 && seen.Count < maxVisited)
        {
            var (at, depth) = queue.Dequeue();
            if (EntityReader.Read(h, at, buf) && BitConverter.ToUInt64(buf, 8) == at && TextOf(h, buf) is { } text && pattern.IsMatch(text))
            {
                found.Add(text);
            }

            if (depth >= maxDepth) { continue; }
            foreach (var child in AtlasReader.Children(h, at))
            {
                if (seen.Add(child)) { queue.Enqueue((child, depth + 1)); }
            }
        }

        return found;
    }

    /// <summary>Bir arayuz ogesinin yazisi (yoksa / okunamazsa null).</summary>
    internal static string? TextAt(IntPtr h, ulong at)
    {
        var buf = new byte[Read];
        return EntityReader.Read(h, at, buf) && BitConverter.ToUInt64(buf, 8) == at ? TextOf(h, buf) : null;
    }

    /// <summary>Arayuz agacinin koku: verilen ogeden ebeveyn zincirinin sonu.</summary>
    internal static ulong Root(IntPtr h, ulong anyElement)
    {
        var root = anyElement;
        for (var i = 0; i < 64; i++)
        {
            if (UiFinder.Reread(h, root) is not { } e || e.ParentPtr == 0) { break; }
            root = e.ParentPtr;
        }

        return root;
    }

    private static string? TextOf(IntPtr h, byte[] buf)
    {
        var length = BitConverter.ToInt64(buf, TextOffset + 0x10);
        var capacity = BitConverter.ToInt64(buf, TextOffset + 0x18);
        if (length is < 4 or > 80 || capacity < length) { return null; }

        if (capacity < 8) { return Encoding.Unicode.GetString(buf, TextOffset, (int)length * 2); }

        var pointer = BitConverter.ToUInt64(buf, TextOffset);
        if (pointer < 0x10000) { return null; }
        var raw = new byte[length * 2];
        return EntityReader.Read(h, pointer, raw) ? Encoding.Unicode.GetString(raw) : null;
    }
}