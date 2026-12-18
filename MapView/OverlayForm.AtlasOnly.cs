namespace Poe2Map;

/// <summary>
///     Gecici liste (17.12.2026), iki dosya:
///     - %LOCALAPPDATA%\poe2-map\atlas-liste.txt (adlar, satir ya da virgul ile) varsa "liste kipi": listedeki
///       haritalarin hedefleri, haritanin herhangi bir ornegine girilince dusuyor ("her haritadan bir tane").
///     - atlas-sadece.txt varsa atlasta yalnizca bu adlardaki haritalar halka ve adla isaretleniyor; o yoksa ve
///       atlas-haric.txt varsa tersi: bu adlar DISINDAKI haritalar. Filtre acikken uyari adlarinin atlas isaretleri de
///       kapaniyor (acilir uyari kutusu calismaya devam ediyor).
///     Ad, oyundaki ad ya da ic kimlik olabilir: "Academy" MapAcademy'ye uyuyor (17.12.2026 yamasindan beri oyunda
///     "Epitaph"). Etiketlerde hep oyunun adi yaziyor. Dosya silinince ya da bosalinca eski hale donuluyor; dosyalarin
///     degisip degismedigine bakiliyor.
/// </summary>
internal sealed partial class OverlayForm
{
    /// <summary>Oyundaki adlar ve ic kimlikler (ikisi de buyuk/kucuk harf duyarsiz).</summary>
    private sealed record AtlasOnlyList(HashSet<string> Names, HashSet<string> Ids, bool Exclude);

    private AtlasOnlyList atlasOnly = new(new(), new(), false);
    private (bool Include, DateTime Stamp) atlasOnlyKey = (true, DateTime.MinValue);
    private bool atlasListMode;
    private DateTime atlasListStamp = DateTime.MinValue;
    private string? enteredArea;

    private static string AtlasOnlyPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "poe2-map", "atlas-sadece.txt");

    private static string AtlasExceptPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "poe2-map", "atlas-haric.txt");

    private static string AtlasListPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "poe2-map", "atlas-liste.txt");

    /// <summary>Atlas okuyucu izleginden: filtre dosyasi degistiyse yeniden okur.</summary>
    private void RefreshAtlasOnly()
    {
        try
        {
            var include = File.Exists(AtlasOnlyPath);
            var path = include ? AtlasOnlyPath : AtlasExceptPath;
            var stamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
            if ((include, stamp) == this.atlasOnlyKey) { return; }
            this.atlasOnlyKey = (include, stamp);

            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in ReadNames(path, stamp))
            {
                names.Add(name);
                ids.Add("Map" + Alnum(name));
                if (name.StartsWith("The ", StringComparison.OrdinalIgnoreCase)) { ids.Add("Map" + Alnum(name[4..])); }
            }

            Volatile.Write(ref this.atlasOnly, new AtlasOnlyList(names, ids, !include));
            CrashLog.Write($"atlas filtresi: {(names.Count == 0 ? "kapali" : $"{names.Count} ad, {(include ? "yalnizca bunlar" : "bunlar disindakiler")}")}", null);
        }
        catch (Exception ex)
        {
            CrashLog.Write("atlas filtresi okunamadi", ex);
        }
    }

    /// <summary>Liste dosyasi degistiyse liste kipini yeniden belirler.</summary>
    private void RefreshAtlasList()
    {
        try
        {
            var stamp = File.Exists(AtlasListPath) ? File.GetLastWriteTimeUtc(AtlasListPath) : DateTime.MinValue;
            if (stamp == this.atlasListStamp) { return; }
            this.atlasListStamp = stamp;

            var count = ReadNames(AtlasListPath, stamp).Length;
            Volatile.Write(ref this.atlasListMode, count > 0);
            CrashLog.Write($"atlas listesi: {(count == 0 ? "kapali" : $"{count} ad")}", null);
        }
        catch (Exception ex)
        {
            CrashLog.Write("atlas listesi okunamadi", ex);
        }
    }

    private static string[] ReadNames(string path, DateTime stamp) =>
        stamp == DateTime.MinValue
            ? Array.Empty<string>()
            : File.ReadAllText(path).Split(new[] { ',', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string Alnum(string text) => new(text.Where(char.IsLetterOrDigit).ToArray());

    /// <summary>Filtre kapaliysa null; aciksa haritanin gosterilip gosterilmeyecegi.</summary>
    private bool? AtlasOnlyMatch(AtlasReader.Node node)
    {
        var only = Volatile.Read(ref this.atlasOnly);
        if (only.Names.Count == 0) { return null; }
        var listed = only.Ids.Contains(node.Id) || only.Names.Contains(node.Name);
        return only.Exclude ? !listed : listed;
    }

    private bool AtlasOnlyOn => Volatile.Read(ref this.atlasOnly).Names.Count > 0;

    /// <summary>
    ///     Atlas okuyucu izleginden, her turda: liste kipinde (ya da filtre acikken) yeni girilen alan bir hedefin
    ///     haritasiysa (ayni kimlik) o hedef duser; hangi ornegine girildigi onemli degil.
    /// </summary>
    private void DropEnteredTargets()
    {
        var area = GameLog.AreaId;
        if (area is null || area == this.enteredArea) { return; }
        this.enteredArea = area;
        this.RefreshAtlasList();
        this.RefreshAtlasOnly();
        if (!Volatile.Read(ref this.atlasListMode) && !this.AtlasOnlyOn) { return; }

        this.ChangeTargets(
            t => t.Any(c => this.Atlas.IdOf(c) == area) ? t.Where(c => this.Atlas.IdOf(c) != area).ToArray() : t,
            false, $"{area} haritasina girildi, dustu");
    }
}
