using System.Text.Json;

namespace Poe2Map;

/// <summary>
///     GGG'nin herkese acik kale API'si (Conquerors of Wraeclast): https://web.poecdn.com/api/endgame-castles/&lt;lig&gt;.
///     17.12.2026: 99 kale, her biri ayri bir savas haritasinda (block_x -22..21, block_y 0..21; atlastaki dugumlerle
///     eslesmiyor), sahibi (faction, account), relative_strength 0..1, commanders, komsulari ve flags. flags hep {}
///     goruldu; topluluk aracina gore blood_moon / under_attack anahtarlari gelebiliyor. Istek kisisel bilgi
///     tasimiyor: hesap suzmesi bu bilgisayarda yapiliyor. Sunucu onbellegi 5 dakika.
/// </summary>
internal static class CastleWarFeed
{
    internal static readonly string[] Factions = { "Ezomyte", "Maraketh", "Karui" };

    private static readonly HttpClient Http = CreateClient();

    internal sealed record Castle(
        int Index, int X, int Y, string Faction, string Account, double Strength, int Commanders,
        int[] Adjacent, DateTime? Captured, bool BloodMoon, bool UnderAttack);

    internal sealed class Snapshot
    {
        internal Snapshot(string league, DateTime? updated, List<Castle> castles)
        {
            this.League = league;
            this.Updated = updated;
            this.Castles = castles;
            this.ByIndex = castles.GroupBy(c => c.Index).ToDictionary(g => g.Key, g => g.First());
        }

        internal string League { get; }
        internal DateTime? Updated { get; }
        internal List<Castle> Castles { get; }
        internal Dictionary<int, Castle> ByIndex { get; }

        internal int Count(string faction) => this.Castles.Count(c => c.Faction == faction);
    }

    /// <summary>Hedef: secilen faction'in kalesine komsu dusman kalesi. Hostile = hedefin kendi faction'i disindaki komsulari.</summary>
    internal readonly record struct Target(Castle Castle, int Friendly, int Hostile);

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; MapRadar)");
        return client;
    }

    /// <summary>Kaleleri indirir; olmazsa null (gunluge yazilir).</summary>
    internal static async Task<Snapshot?> FetchAsync(string league)
    {
        try
        {
            var url = "https://web.poecdn.com/api/endgame-castles/" + Uri.EscapeDataString(league);
            var json = await Http.GetStringAsync(url).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var castles = new List<Castle>();
            foreach (var c in root.GetProperty("data").EnumerateArray())
            {
                var (blood, attack) = Flags(c);
                castles.Add(new Castle(
                    Int(c, "index"), Int(c, "block_x"), Int(c, "block_y"), Text(c, "faction"), Text(c, "account"),
                    c.TryGetProperty("relative_strength", out var s) && s.ValueKind == JsonValueKind.Number ? Math.Clamp(s.GetDouble(), 0, 1) : 0,
                    Int(c, "commanders"),
                    c.TryGetProperty("adjacent_castle_indices", out var a) && a.ValueKind == JsonValueKind.Array
                        ? a.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.Number).Select(v => v.GetInt32()).ToArray()
                        : Array.Empty<int>(),
                    c.TryGetProperty("captured", out var t) && t.ValueKind == JsonValueKind.String && t.TryGetDateTime(out var when) ? when : null,
                    blood, attack));
            }

            DateTime? updated = root.TryGetProperty("meta", out var meta) && meta.ValueKind == JsonValueKind.Object &&
                                meta.TryGetProperty("last_update", out var lu) && lu.ValueKind == JsonValueKind.String &&
                                lu.TryGetDateTime(out var u) ? u : null;
            return new Snapshot(league, updated, castles);
        }
        catch (Exception ex)
        {
            CrashLog.Write($"kale savasi indirilemedi ({league}): {ex.Message}", null);
            return null;
        }
    }

    /// <summary>Secilen faction icin hedefler: en zayif once; dusmanla cevrili olan biraz one aliniyor.</summary>
    internal static List<Target> Targets(Snapshot s, string faction) =>
        s.Castles
            .Where(c => c.Faction != faction)
            .Select(c => new Target(
                c,
                c.Adjacent.Count(i => s.ByIndex.TryGetValue(i, out var n) && n.Faction == faction),
                c.Adjacent.Count(i => s.ByIndex.TryGetValue(i, out var n) && n.Faction != c.Faction)))
            .Where(t => t.Friendly > 0)
            .OrderBy(t => t.Castle.Strength - 0.05 * t.Hostile)
            .ThenBy(t => t.Castle.Commanders)
            .ToList();

    /// <summary>Hesap eslesmesi: "Ad#1234" tam, "Ad" etiketsiz yazildiysa yalniz ad karsilastirilir.</summary>
    internal static bool IsMine(string owner, string account)
    {
        account = account.Trim();
        if (account.Length == 0 || owner.Length == 0) { return false; }
        if (account.Contains('#')) { return owner.Equals(account, StringComparison.OrdinalIgnoreCase); }
        var cut = owner.LastIndexOf('#');
        return (cut > 0 ? owner[..cut] : owner).Equals(account, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Iki indirme arasinda hesabin kalelerinde olanlar (uyari satirlari, Ingilizce: oyun ekraninda gorunuyor).</summary>
    internal static List<string> AccountChanges(Snapshot before, Snapshot now, string account)
    {
        var lines = new List<string>();
        foreach (var old in before.Castles.Where(c => IsMine(c.Account, account)))
        {
            if (!now.ByIndex.TryGetValue(old.Index, out var cur)) { continue; }
            if (!IsMine(cur.Account, account))
            {
                lines.Add($"Castle #{cur.Index} was taken by {cur.Faction}");
                continue;
            }

            if (cur.UnderAttack && !old.UnderAttack) { lines.Add($"Castle #{cur.Index} is under attack"); }
            if (cur.BloodMoon && !old.BloodMoon) { lines.Add($"Blood Moon over castle #{cur.Index}"); }
        }

        return lines;
    }

    private static (bool BloodMoon, bool UnderAttack) Flags(JsonElement castle)
    {
        if (!castle.TryGetProperty("flags", out var flags) || flags.ValueKind != JsonValueKind.Object) { return (false, false); }
        bool blood = false, attack = false;
        foreach (var p in flags.EnumerateObject())
        {
            if (p.Value.ValueKind is JsonValueKind.False or JsonValueKind.Null) { continue; }
            if (p.Value.ValueKind == JsonValueKind.Number && p.Value.TryGetDouble(out var d) && d == 0) { continue; }
            var key = p.Name.Replace("_", "", StringComparison.Ordinal).ToLowerInvariant();
            if (key.Contains("bloodmoon", StringComparison.Ordinal)) { blood = true; }
            if (key.Contains("underattack", StringComparison.Ordinal) || key == "attacked" || key.Contains("siege", StringComparison.Ordinal)) { attack = true; }
        }

        return (blood, attack);
    }

    private static int Int(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : 0;

    private static string Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
}
