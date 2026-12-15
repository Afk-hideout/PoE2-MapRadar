namespace Poe2Map;

/// <summary>
///     Duzlemden duzleme izdusum (3x3 matris, satir satir). Atlas egik bir kamerayla ciziliyor: ayni haritalarin
///     iki andaki panel konumlari arasindaki esleme duz (afin) degil izdusumsel. Canli 15.12.2026, 361 harita:
///     afin uyumun hata ortancasi 75, izdusumun 6.9 panel birimi; komsu haritalar ~140 birim arada.
/// </summary>
internal static class Homography
{
    internal static readonly double[] Identity = { 1, 0, 0, 0, 1, 0, 0, 0, 1 };

    /// <summary>Noktanin izdusumu; nokta kameranin arkasina dusuyorsa null.</summary>
    internal static (double X, double Y)? Apply(double[] h, double x, double y)
    {
        var w = (h[6] * x) + (h[7] * y) + h[8];
        if (w < 1e-9) { return null; }
        return (((h[0] * x) + (h[1] * y) + h[2]) / w, ((h[3] * x) + (h[4] * y) + h[5]) / w);
    }

    /// <summary>Ters izdusum (ek matris / determinant; on taraftaki noktalarin w isareti korunur).</summary>
    internal static double[]? Invert(double[] h)
    {
        double a = h[0], b = h[1], c = h[2], d = h[3], e = h[4], f = h[5], g = h[6], k = h[7], i = h[8];
        var c11 = (e * i) - (f * k);
        var c12 = -((d * i) - (f * g));
        var c13 = (d * k) - (e * g);
        var det = (a * c11) + (b * c12) + (c * c13);
        if (Math.Abs(det) < 1e-12) { return null; }

        return new[]
        {
            c11 / det, -((b * i) - (c * k)) / det, ((b * f) - (c * e)) / det,
            c12 / det, ((a * i) - (c * g)) / det, -((a * f) - (c * d)) / det,
            c13 / det, -((a * k) - (b * g)) / det, ((a * e) - (b * d)) / det,
        };
    }

    /// <summary>
    ///     En kucuk kareler (DLT, h[8] = 1, Hartley olceklemesiyle) uyum; sonra hatasi ortancanin uc katindan
    ///     (en az floor) buyuk noktalar atilip bir kez daha. Hata: kalan noktalarin ortanca sapmasi.
    /// </summary>
    internal static (double[] H, double Error)? FitRobust(List<(double X, double Y, double U, double V)> points, double floor)
    {
        if (Fit(points) is not { } h) { return null; }
        var errors = Errors(h, points);
        var median = Median(errors);
        var keep = new List<(double X, double Y, double U, double V)>(points.Count);
        for (var i = 0; i < points.Count; i++)
        {
            if (errors[i] <= Math.Max(3 * median, floor)) { keep.Add(points[i]); }
        }

        if (keep.Count >= 5 && keep.Count < points.Count && Fit(keep) is { } again)
        {
            h = again;
            median = Median(Errors(h, keep));
        }

        return (h, median);
    }

    /// <summary>
    ///     Afin uyum (son satir 0 0 1), ayni ayiklamayla. Uzaga tasirken izdusumden saglam: izgara -> atlas duzlemi
    ///     izdusumu yuklu bolgenin ~70 izgara otesinde kameranin arkasina dusuyordu; afin canli sinamada 25 izgara
    ///     oteye yon hatasi ortanca 7.5, en cok 14 derece.
    /// </summary>
    internal static double[]? FitAffineRobust(List<(double X, double Y, double U, double V)> points, double floor)
    {
        if (FitAffine(points) is not { } h) { return null; }
        var errors = Errors(h, points);
        var median = Median(errors);
        var keep = new List<(double X, double Y, double U, double V)>(points.Count);
        for (var i = 0; i < points.Count; i++)
        {
            if (errors[i] <= Math.Max(3 * median, floor)) { keep.Add(points[i]); }
        }

        return keep.Count >= 5 && keep.Count < points.Count && FitAffine(keep) is { } again ? again : h;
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

    private static double[]? Fit(List<(double X, double Y, double U, double V)> points)
    {
        var n = points.Count;
        if (n < 5) { return null; }

        double mx = 0, my = 0, mu = 0, mv = 0;
        foreach (var p in points) { mx += p.X; my += p.Y; mu += p.U; mv += p.V; }
        mx /= n; my /= n; mu /= n; mv /= n;

        double spreadSource = 0, spreadTarget = 0;
        foreach (var p in points)
        {
            spreadSource += Math.Sqrt(((p.X - mx) * (p.X - mx)) + ((p.Y - my) * (p.Y - my)));
            spreadTarget += Math.Sqrt(((p.U - mu) * (p.U - mu)) + ((p.V - mv) * (p.V - mv)));
        }

        if (spreadSource < 1e-9 || spreadTarget < 1e-9) { return null; }
        var ss = Math.Sqrt(2) * n / spreadSource;
        var st = Math.Sqrt(2) * n / spreadTarget;

        var m = new double[8, 9];
        foreach (var p in points)
        {
            double x = (p.X - mx) * ss, y = (p.Y - my) * ss, u = (p.U - mu) * st, v = (p.V - mv) * st;
            Accumulate(m, [x, y, 1, 0, 0, 0, -u * x, -u * y], u);
            Accumulate(m, [0, 0, 0, x, y, 1, -v * x, -v * y], v);
        }

        if (Solve(m) is not { } s) { return null; }

        // H = Hedef^-1 * Hn * Kaynak (olceklemeler geri aliniyor)
        double[] normal = { s[0], s[1], s[2], s[3], s[4], s[5], s[6], s[7], 1 };
        double[] source = { ss, 0, -mx * ss, 0, ss, -my * ss, 0, 0, 1 };
        double[] target = { 1 / st, 0, mu, 0, 1 / st, mv, 0, 0, 1 };
        return Multiply(target, Multiply(normal, source));
    }

    private static void Accumulate(double[,] m, double[] row, double value)
    {
        for (var i = 0; i < 8; i++)
        {
            for (var j = 0; j < 8; j++) { m[i, j] += row[i] * row[j]; }
            m[i, 8] += row[i] * value;
        }
    }

    /// <summary>8x8 normal denklemler, kismi pivotlu Gauss.</summary>
    private static double[]? Solve(double[,] m)
    {
        for (var c = 0; c < 8; c++)
        {
            var pivot = c;
            for (var r = c + 1; r < 8; r++) { if (Math.Abs(m[r, c]) > Math.Abs(m[pivot, c])) { pivot = r; } }
            if (Math.Abs(m[pivot, c]) < 1e-12) { return null; }
            if (pivot != c)
            {
                for (var j = 0; j < 9; j++) { (m[c, j], m[pivot, j]) = (m[pivot, j], m[c, j]); }
            }

            for (var r = 0; r < 8; r++)
            {
                if (r == c) { continue; }
                var factor = m[r, c] / m[c, c];
                for (var j = c; j < 9; j++) { m[r, j] -= factor * m[c, j]; }
            }
        }

        var result = new double[8];
        for (var i = 0; i < 8; i++) { result[i] = m[i, 8] / m[i, i]; }
        return result;
    }

    private static double[] Multiply(double[] a, double[] b)
    {
        var r = new double[9];
        for (var i = 0; i < 3; i++)
        {
            for (var j = 0; j < 3; j++)
            {
                r[(i * 3) + j] = (a[i * 3] * b[j]) + (a[(i * 3) + 1] * b[3 + j]) + (a[(i * 3) + 2] * b[6 + j]);
            }
        }

        return r;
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
