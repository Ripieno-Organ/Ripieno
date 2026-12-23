using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Ripieno.Player.Engine.Score;

/// <summary>
/// The organ accompaniment of a Gregorian chant (14 Nov 2026, user: «si parti dal gregoriano»), in the Solesmes manner:
/// few chords, held, changing only on the supports of the phrase (its first note, a long note, the start of a word some
/// notes after the last change), all of them triads of the chant's mode (no diminished one, B flat when the melody
/// sings it), the phrase closing on the chord of the final. The melody stays on top; under it two held voices on the
/// same staff and the bass on a second staff, as in a hymn book, so the organist sees it, hears it and can change it.
/// The chords are chosen together over the whole phrase (cheapest path: few changes, roots on the final and the
/// dominant, the final chord at the ends), the voices placed under the lowest note the melody sings meanwhile.
/// </summary>
public static partial class GabcScore
{
    /// <summary>One held chord: from <see cref="Start"/> for <see cref="Length"/> eighths, as MIDI notes.</summary>
    private sealed record Chord(int Start, int Length, int Bass, int[] Inner);

    private static readonly int[] Semitones = [0, 2, 4, 5, 7, 9, 11];

    private static int Midi(Note n) => (n.Octave + 1) * 12 + Semitones[n.Step] + n.Alter;

    /// <summary>Final and dominant (pitch classes) of the eight modes.</summary>
    private static (int Final, int Dominant) Degrees(int mode) => mode switch
    {
        1 => (2, 9), 2 => (2, 5), 3 => (4, 0), 4 => (4, 9),
        5 => (5, 0), 6 => (5, 9), 7 => (7, 2), _ => (7, 0),
    };

    /// <summary>The mode of the header («mode:6»), else guessed from the last note (the final).</summary>
    private static int ModeOf(string header, List<Measure> measures)
    {
        if (Regex.Match(header, @"^mode:\s*([1-8])", RegexOptions.Multiline) is { Success: true } m) return m.Groups[1].Value[0] - '0';
        int last = Midi(measures.Last(x => x.Notes.Count > 0).Notes[^1]) % 12;
        return last switch { 2 => 1, 4 => 3, 5 => 5, 7 => 7, _ => 1 };
    }

    /// <summary>A triad of the mode: root and pitch classes.</summary>
    private sealed record Triad(int Root, int[] Tones)
    {
        public bool Has(int pc) => Tones.Contains(((pc % 12) + 12) % 12);
    }

    // Major and minor triads on the white keys and with B flat; the diminished ones (B, E with B flat) are left out
    private static readonly Triad[] Natural =
    [
        new(0, [0, 4, 7]), new(2, [2, 5, 9]), new(4, [4, 7, 11]), new(5, [5, 9, 0]), new(7, [7, 11, 2]), new(9, [9, 0, 4]),
    ];
    private static readonly Triad[] Flat =
    [
        new(0, [0, 4, 7]), new(2, [2, 5, 9]), new(5, [5, 9, 0]), new(7, [7, 10, 2]), new(9, [9, 0, 4]), new(10, [10, 2, 5]),
    ];

    private sealed record Sung(int Start, int Duration, int Midi, bool WordStart);

    private static List<Chord> Accompany(List<Measure> measures, int mode)
    {
        var (final, dominant) = Degrees(mode);
        // The melody on one time line, cut into phrases at the bars. At a full or double bar the phrase closes (towards
        // the final) and the organ lifts with the singers; at a quarter or half bar the singers breathe while the
        // organ holds its chord over the breath
        var phrases = new List<(List<Sung> Notes, bool Strong, int End)>();
        int time = 0;
        foreach (var measure in measures)
        {
            var notes = new List<Sung>();
            foreach (var n in measure.Notes)
            {
                notes.Add(new Sung(time, n.Duration, Midi(n), n.Syllabic is "begin" or "single"));
                time += n.Duration;
            }
            bool strong = measure.Bar is 0 or >= 3;
            if (notes.Count > 0) phrases.Add((notes, strong, strong ? time : time + measure.RestAfter));
            time += measure.RestAfter;
        }

        var sung = phrases.SelectMany(p => p.Notes).ToList();
        bool chantFlat = sung.Count(n => n.Midi % 12 == 10) >= sung.Count(n => n.Midi % 12 == 11) && sung.Any(n => n.Midi % 12 == 10);
        var chords = new List<Chord>();
        int previousBass = 48;
        int[]? previousInner = null;
        for (int p = 0; p < phrases.Count; p++)
        {
            var (notes, strong, end) = phrases[p];
            bool last = p == phrases.Count - 1;
            // The supports: the first note, a long note, the start of a word at least three eighths after the last support
            var supports = new List<int> { 0 };
            for (int i = 1; i < notes.Count; i++)
            {
                int since = notes[i].Start - notes[supports[^1]].Start;
                if (notes[i].Duration >= 2 && since >= 2 || notes[i].WordStart && since >= 3) supports.Add(i);
            }
            var segments = supports.Select((s, k) => notes.Skip(s).Take((k + 1 < supports.Count ? supports[k + 1] : notes.Count) - s).ToList()).ToList();
            // B flat or B natural as the phrase sings it; a phrase with no B at all follows the chant (a chant that sings
            // B flat, as mode 6 does, never gets a B natural in a chord: «est.» on G is G minor, not G major)
            bool flat = notes.Any(n => n.Midi % 12 == 10) || !notes.Any(n => n.Midi % 12 == 11) && chantFlat;
            var triads = flat ? Flat : Natural;
            var path = Choose(segments, triads, final, dominant, closing: strong || last, lastOfPiece: last);
            // Hold a chord over the next support when it stays the same
            for (int k = 0; k < segments.Count; k++)
            {
                int start = segments[k][0].Start;
                int until = k + 1 < segments.Count ? segments[k + 1][0].Start : end;
                if (chords.Count > 0 && k > 0 && path[k] == path[k - 1])
                {
                    chords[^1] = chords[^1] with { Length = until - chords[^1].Start };
                    continue;
                }
                var (bass, inner) = Voice(path[k], segments[k], previousBass, previousInner);
                chords.Add(new Chord(start, until - start, bass, inner));
                previousBass = bass;
                previousInner = inner;
            }
        }
        return chords;
    }

    /// <summary>The cheapest chord per segment over the phrase (Viterbi): few changes, roots on the final and the dominant, the final chord to close.</summary>
    private static Triad[] Choose(List<List<Sung>> segments, Triad[] triads, int final, int dominant, bool closing, bool lastOfPiece)
    {
        int n = segments.Count, t = triads.Length;
        var cost = new double[n, t];
        var from = new int[n, t];
        for (int k = 0; k < n; k++)
            for (int c = 0; c < t; c++)
            {
                double own = Cost(triads[c], segments[k], final, dominant, closing && k == n - 1, lastOfPiece && k == n - 1);
                if (k == 0) { cost[k, c] = own; continue; }
                double best = double.MaxValue;
                for (int b = 0; b < t; b++)
                {
                    double v = cost[k - 1, b] + (b == c ? 0 : 1.0);
                    if (v < best) { best = v; from[k, c] = b; }
                }
                cost[k, c] = best + own;
            }
        var path = new Triad[n];
        int at = Enumerable.Range(0, t).MinBy(c => cost[n - 1, c]);
        for (int k = n - 1; k >= 0; k--)
        {
            path[k] = triads[at];
            if (k > 0) at = from[k, at];
        }
        return path;
    }

    private static double Cost(Triad triad, List<Sung> segment, int final, int dominant, bool closing, bool lastOfPiece)
    {
        int support = segment[0].Midi % 12;
        double cost = triad.Has(support) ? 0 : 6;                         // the support note belongs to its chord
        if (triad.Root == support) cost -= 0.2;
        if (triad.Root == final) cost -= 0.6;
        else if (triad.Root == dominant) cost -= 0.3;
        // Long notes heard against the chord a semitone away from one of its tones are a clash
        foreach (var s in segment.Skip(1))
            if (!triad.Has(s.Midi % 12) && triad.Tones.Any(x => Math.Abs(((s.Midi - x) % 12 + 12) % 12) is 1 or 11))
                cost += s.Duration >= 2 ? 0.8 : 0.15;
        if (closing)
        {
            int ending = segment[^1].Midi % 12;
            if (!triad.Has(ending)) cost += 3;
            if (triad.Root == final) cost -= lastOfPiece ? 3 : 1.5;
        }
        return cost;
    }

    /// <summary>
    /// The bass on the root, near the previous bass (F2..E3); two inner voices of the chord held under the lowest note the
    /// melody sings over the segment, the closest to the previous ones.
    /// </summary>
    private static (int Bass, int[] Inner) Voice(Triad triad, List<Sung> segment, int previousBass, int[]? previousInner)
    {
        int bass = Enumerable.Range(41, 12).Where(x => x % 12 == triad.Root).MinBy(x => Math.Abs(x - previousBass));
        int ceiling = segment.Min(s => s.Midi) - 1;
        var below = Enumerable.Range(Math.Max(bass + 3, ceiling - 12), Math.Max(0, ceiling - Math.Max(bass + 3, ceiling - 12) + 1))
            .Where(x => triad.Has(x)).OrderByDescending(x => x).ToList();
        // Two distinct tones, preferring the ones the melody does not have and those near the previous inner voices
        var pairs = from a in below from b in below where a > b && a - b <= 9 && a % 12 != b % 12 select new[] { a, b };
        var choice = pairs.MinBy(pair =>
            (previousInner == null ? Math.Abs(pair[0] - ceiling) : Math.Abs(pair[0] - previousInner[0]) + Math.Abs(pair[1] - previousInner[1]))
            + (segment.Any(s => s.Midi % 12 == pair[0] % 12) ? 1 : 0) + (pair[1] % 12 == triad.Root ? 1 : 0));
        return (bass, choice ?? (below.Count > 0 ? [below[0]] : [bass + 12]));
    }

    private static readonly (int Length, string Type, bool Dot)[] Values =
    [
        (12, "whole", true), (8, "whole", false), (6, "half", true), (4, "half", false), (3, "quarter", true), (2, "quarter", false), (1, "eighth", false),
    ];

    /// <summary>One voice of the accompaniment inside a measure: the chords that sound in it (tied across the bars), rests elsewhere.</summary>
    private static void AddVoice(XElement measure, List<Chord> chords, int measureStart, int length, int voice, int staff, Func<Chord, int[]> pitches)
    {
        int end = measureStart + length, at = measureStart;
        foreach (var chord in chords.Where(c => c.Start < end && c.Start + c.Length > measureStart))
        {
            int from = Math.Max(chord.Start, measureStart), to = Math.Min(chord.Start + chord.Length, end);
            if (from > at) AddPieces(measure, at, from - at, null, voice, staff, false, false);
            AddPieces(measure, from, to - from, pitches(chord), voice, staff, tiedIn: chord.Start < from, tiedOut: chord.Start + chord.Length > to);
            at = to;
        }
        if (end > at) AddPieces(measure, at, end - at, null, voice, staff, false, false);
    }

    private static void AddPieces(XElement measure, int start, int length, int[]? notes, int voice, int staff, bool tiedIn, bool tiedOut)
    {
        var pieces = new List<(int Length, string Type, bool Dot)>();
        for (int left = length; left > 0;)
        {
            var v = Values.First(x => x.Length <= left);
            pieces.Add(v);
            left -= v.Length;
        }
        for (int i = 0; i < pieces.Count; i++)
        {
            bool tieIn = notes != null && (tiedIn || i > 0), tieOut = notes != null && (tiedOut || i < pieces.Count - 1);
            var tones = notes ?? [0];
            for (int k = 0; k < tones.Length; k++)
            {
                var note = new XElement("note");
                if (k > 0) note.Add(new XElement("chord"));
                if (notes == null) note.Add(new XElement("rest"));
                else
                {
                    int midi = tones[k], pc = midi % 12, octave = midi / 12 - 1;
                    // White keys by name, B flat as B with alter -1, other black keys as sharps
                    int step = Array.IndexOf(Semitones, pc), alter = 0;
                    if (step < 0) { if (pc == 10) { step = 6; alter = -1; } else { step = Array.IndexOf(Semitones, pc - 1); alter = 1; } }
                    var pitch = new XElement("pitch", new XElement("step", Steps[step]));
                    if (alter != 0) pitch.Add(new XElement("alter", alter));
                    pitch.Add(new XElement("octave", octave));
                    note.Add(pitch);
                }
                note.Add(new XElement("duration", pieces[i].Length));
                if (tieIn) note.Add(new XElement("tie", new XAttribute("type", "stop")));
                if (tieOut) note.Add(new XElement("tie", new XAttribute("type", "start")));
                note.Add(new XElement("voice", voice), new XElement("type", pieces[i].Type));
                if (pieces[i].Dot) note.Add(new XElement("dot"));
                note.Add(new XElement("staff", staff));
                if (tieIn || tieOut)
                {
                    var tied = new XElement("notations");
                    if (tieIn) tied.Add(new XElement("tied", new XAttribute("type", "stop")));
                    if (tieOut) tied.Add(new XElement("tied", new XAttribute("type", "start")));
                    note.Add(tied);
                }
                measure.Add(note);
                if (notes == null) break;
            }
        }
    }
}
