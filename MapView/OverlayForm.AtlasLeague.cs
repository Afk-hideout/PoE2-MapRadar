using System.Drawing;

namespace Poe2Map;

/// <summary>
///     Conquerors of Wraeclast ligi (17.12.2026): atlastaki lig dugumleri kendi renkleriyle, sisin altindakiler dahil.
///     - Kale (Conquerors_Castle_*): taraf rengiyle cift halka, adi ve altinda "Siege: N missions left". Rehberlere
///       gore kaleye saldirmadan once ona dogrudan bagli butun lig gorevleri bitmeli; atlas verisinde her kaleye 1-3
///       gorev bagli. Kale bitmisse (durum 3) yerine "Conquered" yazar: yan gorevler kalsa bile kusatma bitti.
///       Kaleler atlas boyamasi kapaliyken de cizilir; yuklu olmayan bilinen kaleler modelden.
///     - Gorev (diger Conquerors_* dugumleri): turuncu halka ve adi.
///     - Recruitment Outpost: kucuk yesil halka, "Outpost".
///     Arama ya da uyari adina uyan lig dugumu normal (aranan) cizimle cizilir.
///     Lig gorunumu (varsayilan F7, atlas acikken): yalnizca lig dugumleri; diger haritalar, arama, uyarilar ve rotalar
///     cizilmez, ustte "League view" yazar.
/// </summary>
internal sealed partial class OverlayForm
{
    private static readonly Color MissionColor = Color.FromArgb(255, 150, 40);
    private static readonly Color OutpostColor = Color.FromArgb(110, 220, 120);

    private List<AtlasReader.Node> atlasCastles = new();

    /// <summary>Lig gorunumu: atlasta yalnizca lig dugumleri (kisayol LeagueKey, atlas acikken; kapanip acilinca da kalir).</summary>
    private bool atlasLeagueOnly;
    private bool leagueWasDown;

    /// <summary>Lig gorunumunu acip kapatan kisayol (ayar penceresi, Atlas sekmesi); None = yok.</summary>
    internal Keys LeagueKey = Keys.None;

    private void TrackLeagueKey(bool inFront)
    {
        var key = this.LeagueKey;
        var down = inFront && key != Keys.None && Down((int)(key & Keys.KeyCode)) &&
                   Down(0x11) == key.HasFlag(Keys.Control) &&
                   Down(0x10) == key.HasFlag(Keys.Shift) &&
                   Down(0x12) == key.HasFlag(Keys.Alt);
        if (down && !this.leagueWasDown && GameLog.AtlasOpen == true)
        {
            this.atlasLeagueOnly = !this.atlasLeagueOnly;
            CrashLog.Write($"atlas lig gorunumu {(this.atlasLeagueOnly ? "acik" : "kapali")}", null);
        }

        this.leagueWasDown = down;
    }
    private string atlasLeagueLogged = "";

    private static Color CastleColor(string id) =>
        id.Contains("Ezomyte", StringComparison.Ordinal) ? Color.FromArgb(90, 150, 255) :
        id.Contains("Maraketh", StringComparison.Ordinal) ? Color.FromArgb(240, 190, 70) :
        id.Contains("Karui", StringComparison.Ordinal) ? Color.FromArgb(80, 220, 140) :
        id.Contains("Vampire", StringComparison.Ordinal) ? Color.FromArgb(225, 60, 80) :
        Color.FromArgb(230, 230, 230);

    /// <summary>Bilinen kaleler (atlas modeli tazelenince); degisince bir kez log'a yazar.</summary>
    private void RefreshLeagueCastles()
    {
        this.atlasCastles = this.atlasKnown.Where(n => AtlasModel.LeagueOf(n.Id) == AtlasModel.League.Castle).ToList();
        var text = string.Join("; ", this.atlasCastles.OrderBy(n => n.Name).Select(n =>
        {
            if (n.Completed) { return $"{n.Name} [{n.X},{n.Y}] alindi"; }
            var (left, total) = this.Atlas.Siege((n.X, n.Y));
            return $"{n.Name} [{n.X},{n.Y}] {left}/{total}";
        }));
        if (text == this.atlasLeagueLogged) { return; }
        this.atlasLeagueLogged = text;
        CrashLog.Write($"atlas lig katmani: {this.atlasCastles.Count} kale (kalan/toplam gorev): {text}", null);
    }

    /// <summary>Lig dugumunu kendi stiliyle cizer; lig dugumu degilse false (normal cizim).</summary>
    private bool PaintLeagueNode(Graphics g, AtlasReader.Node node, PointF p, float radius, bool wanted)
    {
        switch (AtlasModel.LeagueOf(node.Id))
        {
            case AtlasModel.League.Castle:
            {
                var color = CastleColor(node.Id);
                var outer = radius + 5;
                g.DrawEllipse(AtlasPen(color, 3f), p.X - radius, p.Y - radius, radius * 2, radius * 2);
                g.DrawEllipse(AtlasPen(color, 2f), p.X - outer, p.Y - outer, outer * 2, outer * 2);
                DrawAtlasText(g, node.Name, color, p.X, p.Y - outer - 17);
                var (left, total) = this.Atlas.Siege((node.X, node.Y));
                if (node.Completed)
                {
                    DrawAtlasText(g, "Conquered", color, p.X, p.Y + outer + 2);
                }
                else if (total > 0)
                {
                    var siege = left == 0 ? "Siege: missions done" : left == 1 ? "Siege: 1 mission left" : $"Siege: {left} missions left";
                    DrawAtlasText(g, siege, color, p.X, p.Y + outer + 2);
                }

                return true;
            }

            case AtlasModel.League.Mission:
                if (wanted)
                {
                    g.DrawEllipse(AtlasPen(MissionColor, 2f), p.X - radius, p.Y - radius, radius * 2, radius * 2);
                    DrawAtlasText(g, node.Name, MissionColor, p.X, p.Y - radius - 17);
                }

                return true;

            case AtlasModel.League.Outpost:
                if (wanted)
                {
                    var r = radius * 0.7f;
                    g.DrawEllipse(AtlasPen(OutpostColor, 2f), p.X - r, p.Y - r, r * 2, r * 2);
                    DrawAtlasText(g, "Outpost", OutpostColor, p.X, p.Y - r - 17);
                }

                return true;

            default:
                return false;
        }
    }

    /// <summary>Oyunun su an yuklu tutmadigi ama atlas hafizasinda olan kaleler (modelin tahmin ettigi yerde).</summary>
    private void PaintFarLeagueCastles(Graphics g, Size size, Dictionary<(int, int), PointF> places, float radius)
    {
        if (this.atlasModel is null) { return; }
        foreach (var node in this.atlasCastles)
        {
            var cell = (node.X, node.Y);
            if (node.Completed || node.Failed || this.atlasLoaded.Contains(cell)) { continue; }
            if (this.ModelPoint(size, cell) is not { } p) { continue; }

            places.TryAdd(cell, p);
            if (p.X < 0 || p.Y < 0 || p.X > size.Width || p.Y > size.Height) { continue; }
            this.PaintLeagueNode(g, node, p, radius, true);
        }
    }
}
