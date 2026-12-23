using Ripieno.Player.Engine.Midi;

namespace Ripieno.Player.Engine.Liturgy;

/// <summary>
/// Where the verses of a hymn begin in a MIDI file. A hymn written out with its verses repeats the same
/// melody two or more times: the melody (the highest note at each onset) is compared with itself at every
/// possible period, and the smallest period that explains the whole piece gives the verse boundaries.
/// A piece that does not repeat is one verse: the organist repeats it from the start for the next verse.
/// Marker texts named "Strofa" or "Verse" in the file win over the analysis.
/// </summary>
public static class VerseFinder
{
    /// <summary>Onsets closer than this (seconds) are one chord.</summary>
    private const double ChordWindow = 0.04;

    /// <summary>Share of the melody notes that must match for a period to be a verse.</summary>
    private const double MatchShare = 0.9;

    private const int MinIntroPeriod = 16;          // melody notes: a verse shorter than this is not searched with an intro
    private const int MaxIntroNotes = 64;           // longest intro (in melody notes) the search allows
    private const int MaxNotesForIntroSearch = 4000;

    /// <summary>Starts of the verses in seconds, the first one 0; at least one element.</summary>
    public static IReadOnlyList<double> Find(MidiSong song)
    {
        var marked = FromMarkers(song);
        if (marked.Count > 1) return marked;

        var melody = Melody(song);
        int n = melody.Count;
        if (n < 8) return [0.0];
        for (int period = 4; period <= n / 2; period++)
        {
            int verses = (int)Math.Round((double)n / period);
            if (verses < 2 || Math.Abs(n - verses * period) > period * 0.15) continue;
            if (!Repeats(melody, period)) continue;
            var starts = new List<double> { 0.0 };
            for (int v = 1; v < verses; v++)
                if (v * period < n) starts.Add(melody[v * period].Seconds);
            return starts;
        }
        return FindWithIntro(melody);
    }

    /// <summary>
    /// Hymns written out with an intro and/or a coda around the verses do not repeat from the very first note: the verse
    /// is searched from an offset (the intro, at most <see cref="MaxIntroNotes"/> melody notes) and the tail after the last
    /// full copy is allowed. The first verse still starts at 0 (it plays the intro); the others start where the verse does.
    /// </summary>
    private static IReadOnlyList<double> FindWithIntro(List<(double Seconds, int Pitch, double Gap)> melody)
    {
        int n = melody.Count;
        if (n < 2 * MinIntroPeriod || n > MaxNotesForIntroSearch) return [0.0];
        for (int period = MinIntroPeriod; period <= n / 2; period++)
        {
            // The offset that matches best wins: a neighbour that only misses the first pair would put the boundary a note early
            int best = -1;
            double bestShare = 0;
            for (int offset = 1; offset <= Math.Min(MaxIntroNotes, n - 2 * period); offset++)
            {
                double share = MatchRatio(melody, period, offset);
                if (share >= MatchShare && share > bestShare) { best = offset; bestShare = share; }
            }
            if (best < 0) continue;
            var starts = new List<double> { 0.0 };
            for (int at = best + period; at < n - period / 2; at += period) starts.Add(melody[at].Seconds);
            if (starts.Count >= 2) return starts;
        }
        return [0.0];
    }

    private static List<double> FromMarkers(MidiSong song)
    {
        var starts = new List<double>();
        foreach (var e in song.Events)
            if (e.Kind == MidiSongEventKind.Marker && e.Text is { } text && IsVerseMarker(text)) starts.Add(e.Seconds);
        if (starts.Count > 0 && starts[0] > 0.5) starts.Insert(0, 0.0);
        return starts;
    }

    private static bool IsVerseMarker(string text) =>
        text.StartsWith("Strofa", StringComparison.OrdinalIgnoreCase) || text.StartsWith("Vers", StringComparison.OrdinalIgnoreCase);

    /// <summary>The highest note at each onset, with the time to the next onset.</summary>
    internal static List<(double Seconds, int Pitch, double Gap)> Melody(MidiSong song)
    {
        var onsets = new List<(double Seconds, int Pitch)>();
        foreach (var e in song.Events)
        {
            if (e.Kind != MidiSongEventKind.NoteOn) continue;
            if (onsets.Count > 0 && e.Seconds - onsets[^1].Seconds < ChordWindow)
            {
                if (e.Data1 > onsets[^1].Pitch) onsets[^1] = (onsets[^1].Seconds, e.Data1);
            }
            else onsets.Add((e.Seconds, e.Data1));
        }
        var melody = new List<(double, int, double)>(onsets.Count);
        for (int i = 0; i < onsets.Count; i++)
        {
            double gap = i + 1 < onsets.Count ? onsets[i + 1].Seconds - onsets[i].Seconds : 0;
            melody.Add((onsets[i].Seconds, onsets[i].Pitch, gap));
        }
        return melody;
    }

    /// <summary>True when the melody <paramref name="period"/> notes later has the same pitches and the same rhythm.</summary>
    private static bool Repeats(List<(double Seconds, int Pitch, double Gap)> melody, int period) => MatchRatio(melody, period, 0) >= MatchShare;

    /// <summary>The share of melody notes (from <paramref name="from"/>) that the melody <paramref name="period"/> notes later repeats; 0 when it clearly does not.</summary>
    private static double MatchRatio(List<(double Seconds, int Pitch, double Gap)> melody, int period, int from)
    {
        int compared = 0, same = 0;
        for (int i = from; i + period < melody.Count; i++)
        {
            var a = melody[i];
            var b = melody[i + period];
            compared++;
            bool rhythm = a.Gap <= 0 || b.Gap <= 0 || Math.Abs(a.Gap - b.Gap) <= Math.Max(a.Gap, b.Gap) * 0.25 + 0.03;
            if (a.Pitch == b.Pitch && rhythm) same++;
            if (from > 0 && compared >= 8 && compared - same > compared * (1 - MatchShare) + 1) return 0;   // fail fast: the offset search tries many
        }
        return compared > 0 ? (double)same / compared : 0;
    }
}
