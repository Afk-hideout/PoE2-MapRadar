namespace Poe2Map;

/// <summary>
///     Duzlemden duzleme afin esleme (3x3 matris satir satir, son satir 0 0 1). Atlasta haritanin izgara yerinden
///     ekran yerine (OverlayForm.AtlasWorld.cs): atlas egik bir kamerayla ciziliyor ama ekran ortasinin cevresinde
///     afin yeterli ve egik kamerada duz cizgi duz kaldigi icin merkezden bakan yon uzakta da dogru. Izdusum (DLT)
///     uyumu uzaga tasirken isaret degistirip haritayi ters yone atiyordu (16.12.2026), o yuzden kaldirildi.
/// </summary>
internal static class Homography
{
    internal static (double X, double Y)? Apply(double[] h, double x, double y)
    {
        var w = (h[6] * x) + (h[7] * y) + h[8];
        if (w < 1e-9) { return null; }
        return (((h[0] * x) + (h[1] * y) + h[2]) / w, ((h[3] * x) + (h[4] * y) + h[5]) / w);
    }

    /// <summary>
    ///     En kucuk kareler afin uyum; sonra hatasi ortancanin uc katindan (en az floor) buyuk noktalar atilip bir kez
    ///     daha. Hata: kalan noktalarin ortanca sapmasi.
    /// </summary>
    internal static (double[] H, double Error)? FitAffineRobust(List<(double X, double Y, double U, double V)> points, double floor)
    {
        if (FitAffine(points) is not { } h) { return null; }
        var errors = Errors(h, points);
        var median = Median(errors);
        var keep = new List<(double X, double Y, double U, double V)>(points.Count);
        for (var i = 0; i < points.Count; i++)
        {
            if (errors[i] <= Math.Max(3 * median, floor)) { keep.Add(points[i]); }
        }

        if (keep.Count >= 5 && keep.Count < points.Count && FitAffine(keep) is { } again)
        {
            h = again;
            median = Median(Errors(h, keep));
        }

        return (h, median);
    }

    private static double[]? FitAffine(List<(double X, double Y, double U, double V)> points)
    {
        var n = points.Count;
        if (n < 3) { return null; }

        double mx = 0, my = 0;
        foreach (var p in points) { mx += p.X; my += p.Y; }
        mx /= n;
        my /= n;

        double sxx = 0, sxy = 0, syy = 0, su = 0, sv = 0, sxu = 0, syu = 0, sxv = 0, syv = 0;
        foreach (var p in points)
        {
            var x = p.X - mx;
            var y = p.Y - my;
            sxx += x * x; sxy += x * y; syy += y * y;
            su += p.U; sv += p.V;
            sxu += x * p.U; syu += y * p.U; sxv += x * p.V; syv += y * p.V;
        }

        var det = (sxx * syy) - (sxy * sxy);
        if (Math.Abs(det) < 1e-9) { return null; }

        var a = ((sxu * syy) - (syu * sxy)) / det;
        var b = ((syu * sxx) - (sxu * sxy)) / det;
        var d = ((sxv * syy) - (syv * sxy)) / det;
        var e = ((syv * sxx) - (sxv * sxy)) / det;
        return new[] { a, b, (su / n) - (a * mx) - (b * my), d, e, (sv / n) - (d * mx) - (e * my), 0, 0, 1 };
    }

    private static double[] Errors(double[] h, List<(double X, double Y, double U, double V)> points)
    {
        var errors = new double[points.Count];
        for (var i = 0; i < points.Count; i++)
        {
            var p = points[i];
            errors[i] = Apply(h, p.X, p.Y) is { } q ? Math.Sqrt(((q.X - p.U) * (q.X - p.U)) + ((q.Y - p.V) * (q.Y - p.V))) : double.MaxValue;
        }

        return errors;
    }

    private static double Median(double[] values)
    {
        if (values.Length == 0) { return double.MaxValue; }
        var sorted = (double[])values.Clone();
        Array.Sort(sorted);
        return sorted[sorted.Length / 2];
    }
}
