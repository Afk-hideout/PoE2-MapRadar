using System.Diagnostics;

namespace Poe2Map;

/// <summary>
///     Kare bolumlerinin suresini toplayip 30 saniyede bir gunluge yazar ("kare bolumleri").
///     Radar titrediginde ya da islemciyi doldurdugunda hangi bolumun pahali oldugu, saniyede
///     kac kare cizildigi ve surecin ne kadar islemci/bellek kullandigi buradan okunuyor.
///     Yalnizca arayuz is parcacigindan cagriliyor.
/// </summary>
internal sealed class PaintProfile
{
    internal const int Read = 0;
    internal const int Window = 1;
    internal const int Paint = 2;
    internal const int Terrain = 3;
    internal const int Paths = 4;
    internal const int Monsters = 5;
    internal const int Mechanics = 6;
    internal const int Loot = 7;
    internal const int Atlas = 8;
    internal const int CacheBuild = 9;
    internal const int Present = 10;
    internal const int Tick = 11;

    private static readonly string[] Names =
        ["okuma", "pencere", "cizim", "zemin", "yollar", "canavarlar", "mekanik", "loot", "atlas", "zemin onbellegi", "basma", "tik"];

    private const int WindowSeconds = 30;

    private readonly long[] ticks = new long[Names.Length];
    private readonly int[] counts = new int[Names.Length];
    private readonly long[] peaks = new long[Names.Length];
    private long windowStart = Stopwatch.GetTimestamp();
    private TimeSpan cpuStart = CurrentCpu();
    private int steps;
    private long lastVisibleStep;
    private long longestGap;
    private int longGaps;
    private long pixelsChanged;
    private long pixelsTotal;
    private int sameFrames;
    private int slides;

    internal static long Now => Stopwatch.GetTimestamp();

    internal void Add(int section, long since)
    {
        var spent = Stopwatch.GetTimestamp() - since;
        this.ticks[section] += spent;
        this.counts[section]++;
        if (spent > this.peaks[section]) { this.peaks[section] = spent; }
    }

    /// <summary>Yeni ekrana basma yolunda bir karenin ekrana gonderilen ve toplam piksel sayisi.</summary>
    internal void AddPixels(long changed, long total)
    {
        this.pixelsChanged += changed;
        this.pixelsTotal += total;
        if (changed == 0) { this.sameFrames++; }
    }

    /// <summary>Satirin sonuna eklenen, ekrana basma yoluna ozel bilgi.</summary>
    internal Func<string>? Extra;

    /// <summary>Icerik yeniden cizilmeden yalnizca katmanlarin kaydirildigi adim.</summary>
    internal void AddSlide() => this.slides++;

    /// <summary>Bir adim bitti; pencere doldugunda ozeti yazar.</summary>
    internal void Step(bool visible)
    {
        var now = Stopwatch.GetTimestamp();

        // En uzun ara yalnizca gorunurken sayiliyor: gizliyken adimlar bilerek seyrek.
        if (visible && this.lastVisibleStep != 0)
        {
            var gap = now - this.lastVisibleStep;
            this.longestGap = Math.Max(this.longestGap, gap);
            if (gap > Stopwatch.Frequency / 30) { this.longGaps++; }
        }
        this.lastVisibleStep = visible ? now : 0;
        this.steps++;

        if (now - this.windowStart >= WindowSeconds * Stopwatch.Frequency) { this.Flush(now); }
    }

    private static TimeSpan CurrentCpu()
    {
        using var self = Process.GetCurrentProcess();
        return self.TotalProcessorTime;
    }

    private void Flush(long now)
    {
        var seconds = (now - this.windowStart) / (double)Stopwatch.Frequency;
        using var self = Process.GetCurrentProcess();
        var cpu = self.TotalProcessorTime;
        var core = (cpu - this.cpuStart).TotalSeconds / seconds * 100;

        var parts = new List<string>();
        for (var i = 0; i < Names.Length; i++)
        {
            if (this.counts[i] == 0) { continue; }
            var ms = this.ticks[i] * 1000.0 / Stopwatch.Frequency / this.counts[i];
            var peak = this.peaks[i] * 1000.0 / Stopwatch.Frequency;
            parts.Add($"{Names[i]} {ms:0.00}/{peak:0.0} ms" + (i == CacheBuild ? $" x{this.counts[i]}" : ""));
        }

        CrashLog.Write(
            $"kare bolumleri ({seconds:0} s): {this.steps / seconds:0} adim/sn, {this.counts[Paint] / seconds:0} cizim/sn, " +
            $"en uzun ara {this.longestGap * 1000.0 / Stopwatch.Frequency:0} ms ({this.longGaps} kez >33 ms), islemci %{core:0} cekirdek, " +
            $"bellek {self.WorkingSet64 / (1024 * 1024)} MB | ortalama/en uzun: {string.Join(", ", parts)}" +
            (this.pixelsTotal == 0 ? "" : $" | degisen piksel %{100.0 * this.pixelsChanged / this.pixelsTotal:0.0}, ayni kare {this.sameFrames}, kaydirma {this.slides / seconds:0}/sn, {this.Extra?.Invoke()}"), null);

        Array.Clear(this.ticks);
        Array.Clear(this.counts);
        Array.Clear(this.peaks);
        this.steps = 0;
        this.longestGap = 0;
        this.longGaps = 0;
        this.pixelsChanged = 0;
        this.pixelsTotal = 0;
        this.sameFrames = 0;
        this.slides = 0;
        this.windowStart = now;
        this.cpuStart = cpu;
    }
}
