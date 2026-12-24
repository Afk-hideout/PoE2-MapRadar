using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace Poe2Map;

/// <summary>
///     Harita kayarken yeniden cizmemek (24.12.2026).
///
///     Oyuncu yururken haritadaki her sey (yollar, canavarlar, yazilar) zeminle birlikte ayni miktarda kayiyor. O yuzden
///     yeni ekrana basma yolunda her adimda yalnizca katmanlarin yeri degistiriliyor; ekran karti icin bu bir sey degil.
///     Icerik (canavarlarin yeri, yolun basi) ContentMs'de bir yeniden ciziliyor ve haritaya cakili duran bir goruntuye
///     yaziliyor: yerinden oynamayan yazi ayni piksele dustugu icin yeniden yuklenmiyor.
///
///     Oyuncu isareti ekranda durup harita altindan kaydigi icin ayri, kucuk bir katman.
///
///     Atlas, Favours penceresi, bildirim gibi ekrana cakili seylerde kaydirma yok; onlar her degisimde ciziliyor.
/// </summary>
internal sealed partial class OverlayForm
{
    /// <summary>Icerik goruntusunun pencereden her yonde fazlasi: bu kadar kayana dek ayni goruntu kullaniliyor.</summary>
    private const int SlideMargin = 96;

    /// <summary>Haritada icerigin yeniden cizilme araligi; kayma bundan bagimsiz, her adimda.</summary>
    private const long ContentMs = 30;

    /// <summary>Uzun suredir hicbir sey degismiyorsa (kasabada durma, atlasa bakma) arama araligi.</summary>
    private const int RestFrames = 40;
    private const long RestMs = 100;

    private const int MarkSize = 44;

    /// <summary>Haritadaki isaret ve yazilar pencerenin ne kadar disina cizilsin (kaydirinca kenardan gec gelmesinler).</summary>
    private int CullEdge => this.composer is null ? 20 : SlideMargin;

    private bool screenItems;
    private bool slides;
    private Point anchor;
    private Point contentAt;
    private Point contentOrigin;

    /// <summary>Son icerik karesinden beri gereken sey yalnizca kaymaysa kaydirir. false: icerik yeniden cizilmeli.</summary>
    private bool Slide(CompositionPresenter c)
    {
        if (!this.slides || this.calibrating) { return false; }

        using var m = this.MapMatrix();
        if (m is null || !this.TilesFit(m)) { return false; }

        var origin = TileOrigin(m);
        var dx = this.contentOrigin.X - origin.X;
        var dy = this.contentOrigin.Y - origin.Y;
        if (Math.Abs(dx) > SlideMargin || Math.Abs(dy) > SlideMargin) { return false; }

        var changed = this.PlaceTiles(c, m);
        changed |= c.Move(c.Moving, this.contentAt.X + dx, this.contentAt.Y + dy);
        changed |= this.PlaceMark(c, m);
        this.Profile.AddSlide();
        if (changed && !c.Commit()) { this.RecoverComposer(); }
        return true;
    }

    /// <summary>
    ///     Icerik karesinin baslangici: haritanin yeri belirlenir ve goruntunun penceredeki yeri secilir. Harita kipinde
    ///     goruntu haritaya cakili: kenar payi dolana dek ayni harita noktasi goruntunun ayni pikseline dusuyor.
    /// </summary>
    private void PlaceContent()
    {
        this.contentAt = new Point(-SlideMargin, -SlideMargin);
        if (this.lastLook.Atlas is { Visible: true }) { return; } // atlas cizilecek, harita degil

        using var m = this.MapMatrix();
        if (m is null) { return; }

        var origin = TileOrigin(m);
        if (Math.Abs(origin.X - this.anchor.X) > SlideMargin || Math.Abs(origin.Y - this.anchor.Y) > SlideMargin) { this.anchor = origin; }
        this.contentOrigin = origin;
        this.contentAt.Offset(this.anchor.X - origin.X, this.anchor.Y - origin.Y);
    }

    /// <summary>Icerik karesinin sonunda oyuncu isareti: haritada gorunur, baska her yerde gizli.</summary>
    private bool ShowMark(CompositionPresenter c)
    {
        if (!this.terrainInFrame) { return c.Show(c.Mark, false); }

        if (c.Mark.Surface == IntPtr.Zero)
        {
            using var image = new Bitmap(MarkSize, MarkSize, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(image)) { DrawPlayerMark(g, new PointF(MarkSize / 2f, MarkSize / 2f)); }
            var bits = image.LockBits(new Rectangle(Point.Empty, image.Size), ImageLockMode.ReadOnly, image.PixelFormat);
            c.Upload(c.Mark, bits.Scan0, bits.Stride, image.Size, new Rectangle(Point.Empty, image.Size));
            image.UnlockBits(bits);
        }

        using var m = this.MapMatrix();
        var changed = m is not null && this.PlaceMark(c, m);
        return c.Show(c.Mark, true) | changed;
    }

    /// <summary>
    ///     Isaretin yeri, zeminin piksele yuvarlanmamis donusumuyle: harita ortaliyken hep ayni nokta. Yuvarlanmisla
    ///     hesaplaninca yururken bir piksel ileri geri titriyordu.
    /// </summary>
    private bool PlaceMark(CompositionPresenter c, Matrix m)
    {
        if (this.Player is not { } p) { return false; }

        var at = new[] { new PointF(p.CellX + this.MapOffsetX, p.CellY + this.MapOffsetY) };
        m.TransformPoints(at);
        return c.Move(c.Mark, (int)MathF.Round(at[0].X) - (MarkSize / 2), (int)MathF.Round(at[0].Y) - (MarkSize / 2));
    }
}
