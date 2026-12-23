using System.Globalization;
using Ripieno.Player.Engine.Loading;

namespace Ripieno.Player;

/// <summary>What the loading page says about a load, the same in every front end (WPF, Avalonia): no drawing here.</summary>
public static class LoadProgressText
{
    /// <summary>Once all the bytes are read the sound is being prepared.</summary>
    public static string Step(LoadProgress p) => p.Preparing ? L.T("Preparazione dei registri dal vivo…")
        : p.Fraction >= 1 ? L.T("Preparazione…") : L.F("Caricamento campioni: {0}", p.CurrentRank);

    /// <summary>Fixed width (for a mono font) so the line does not shift while the numbers change: " 10% · file 0010 / 8192".</summary>
    public static string Count(LoadProgress p)
    {
        if (p.PrepTotal > 0 && p.FilesDone >= p.FilesTotal)
        {
            int d = p.PrepTotal.ToString(CultureInfo.InvariantCulture).Length;
            return string.Create(CultureInfo.InvariantCulture, $"{(int)(100.0 * p.Fraction),3}% · canne {p.PrepDone.ToString("D" + d, CultureInfo.InvariantCulture)} / {p.PrepTotal.ToString("D" + d, CultureInfo.InvariantCulture)}");
        }
        int digits = Math.Max(1, p.FilesTotal.ToString(CultureInfo.InvariantCulture).Length);
        string done = p.FilesDone.ToString("D" + digits, CultureInfo.InvariantCulture), all = p.FilesTotal.ToString("D" + digits, CultureInfo.InvariantCulture);
        return string.Create(CultureInfo.InvariantCulture, $"{(int)(100.0 * p.Fraction),3}% · file {done} / {all}");
    }

    public static string Ram(LoadProgress p) => string.Create(CultureInfo.InvariantCulture, $"RAM {p.BytesLoaded / 1073741824.0,5:0.00} GB");

    /// <summary>
    /// Changes only when a second passes or the estimate changes: a page keeps the last key and writes <see cref="Time"/>
    /// again only when this differs, so a 2 Hz timer allocates next to nothing.
    /// </summary>
    public static long TimeKey(TimeSpan elapsed, LoadProgress? last) =>
        (long)elapsed.TotalSeconds * 100000 + (last?.Remaining(elapsed) is { } r ? (long)r.TotalSeconds + 1 : 0);

    /// <summary>Time passed, and the time still needed once there is an estimate (nothing until then: user, 5 Nov 2026).</summary>
    public static string Time(TimeSpan elapsed, LoadProgress? last)
    {
        string passed = elapsed.ToString(@"mm\:ss", CultureInfo.InvariantCulture);
        return last is { Fraction: < 1 } && last.Remaining(elapsed) is { } left
            ? L.F("trascorso {0} · mancano circa {1}", passed, left.ToString(@"mm\:ss", CultureInfo.InvariantCulture))
            : L.F("trascorso {0}", passed);
    }
}
