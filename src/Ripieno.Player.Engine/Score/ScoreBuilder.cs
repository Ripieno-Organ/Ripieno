using Ripieno.Player.Engine.Recording;

namespace Ripieno.Player.Engine.Score;

/// <summary>
/// Turns a recorded performance into a MusicXML 3.1 partwise score: one part per manual (the
/// pedalboard last, in bass clef; a wide manual on a grand staff), notes quantised to the grid
/// with triplets where the attacks fall on thirds of a beat, the key guessed from the notes,
/// chords, up to four voices per part, rests in the gaps and ties across bar lines. Written for
/// Score Creator's reader (type names, dots, voice, chord, tie) and MuseScore.
/// </summary>
public static class ScoreBuilder
{
    private static readonly string[] SharpSteps = ["C", "C", "D", "D", "E", "F", "F", "G", "G", "A", "A", "B"];
    private static readonly int[] SharpAlters = [0, 1, 0, 1, 0, 0, 1, 0, 1, 0, 1, 0];
    private static readonly string[] FlatSteps = ["C", "D", "D", "E", "E", "F", "G", "G", "A", "A", "B", "B"];
    private static readonly int[] FlatAlters = [0, -1, 0, -1, 0, 0, -1, 0, -1, 0, -1, 0];
    private static readonly (string Name, int Quarters64)[] Types =
        [("whole", 256), ("half", 128), ("quarter", 64), ("eighth", 32), ("16th", 16), ("32nd", 8), ("64th", 4)];

    // Krumhansl-Kessler key profiles, from the tonic up
    private static readonly double[] MajorProfile = [6.35, 2.23, 3.48, 2.33, 4.38, 4.09, 2.52, 5.19, 2.39, 3.66, 2.29, 2.88];
    private static readonly double[] MinorProfile = [6.33, 2.68, 3.52, 5.38, 2.60, 3.53, 2.54, 4.75, 3.98, 2.69, 3.34, 3.17];
    // Key signature of the major key on each tonic pitch class (F# rather than Gb)
    private static readonly int[] MajorFifths = [0, -5, 2, -3, 4, -1, 6, 1, -4, 3, -2, 5];

    private const int MiddleC = 60;
    private const int GrandStaffRange = 24;           // semitones: a manual wider than two octaves gets two staves
    private const int GrandStaffMinRange = 14;       // ...or a ninth when both clefs carry a fifth of the notes
    private const int SingleStaffBassBelow = 55;      // one staff: bass clef only when the notes lie mostly under G3
    private const int MaxVoicesOneStaff = 4;
    private const int MaxVoicesPerStaffOfTwo = 2;
    private const int MinNotesForKey = 6;              // fewer notes say too little: C major

    /// <summary>A note or chord on the grid: start and end in grid units from the first note.</summary>
    private sealed class Chord
    {
        public int On, Off;
        public readonly List<int> Pitches = new();
        public double MeanPitch => Pitches.Average();
    }

    private sealed class Staff
    {
        public bool Bass;
        public int MaxVoices;
        public readonly List<List<Chord>> Voices = new();
    }

    private sealed class Part
    {
        public string Name = "";
        public int Manual;
        public bool Pedal;
        public readonly List<Staff> Staves = new();

        public int Bars(int barUnits)
        {
            int end = Staves.SelectMany(s => s.Voices).SelectMany(v => v).Select(c => c.Off).DefaultIfEmpty(0).Max();
            return Math.Max(1, (end + barUnits - 1) / barUnits);
        }
    }

    /// <summary>
    /// The time grid, per quarter note: <see cref="Units"/> units in a quarter; a beat marked
    /// ternary snaps to thirds and is written as a triplet, the others to <see cref="Division"/>.
    /// </summary>
    private sealed class Grid(int division)
    {
        public int Division { get; } = division;
        public int Units { get; set; } = division;
        public bool[] Ternary { get; set; } = [];

        public bool IsTernary(int beat) => beat >= 0 && beat < Ternary.Length && Ternary[beat];

        private int BeatOf(double quarters) => (int)Math.Floor(quarters + 1e-9);

        public int Snap(double quarters) => IsTernary(BeatOf(quarters))
            ? (int)Math.Round(quarters * 3) * (Units / 3)
            : (int)Math.Round(quarters * Division) * (Units / Division);

        /// <summary>The smallest length at this point of the grid.</summary>
        public int Step(double quarters) => IsTernary(BeatOf(quarters)) ? Units / 3 : Units / Division;
    }

    /// <summary>How each pitch class is written in the key found.</summary>
    private sealed record Spelling(int Fifths, bool Minor, string[] Steps, int[] Alters);

    /// <summary>One written value: a note or rest of <see cref="Units"/>, maybe one of a triplet.</summary>
    private readonly record struct Piece(string Type, int Dots, int Units, bool Tuplet, bool TupletStart, bool TupletStop);

    public static string ToMusicXml(IReadOnlyList<NoteEvent> notes, IReadOnlyList<string> manualNames, ScoreOptions options) =>
        ScoreXmlWriter.Write(Build(notes, manualNames, options));

    /// <summary>The score of a performance, ready to write as MusicXML or to draw on staves.</summary>
    public static ScoreModel Build(IReadOnlyList<NoteEvent> notes, IReadOnlyList<string> manualNames, ScoreOptions options)
    {
        if (options.Division < 1) throw new ArgumentOutOfRangeException(nameof(options), "Division must be at least 1");
        if (options.Bpm <= 0) throw new ArgumentOutOfRangeException(nameof(options), "Bpm must be positive");
        if (options.BeatsPerBar * 4 * options.Division / options.BeatUnit < 1)
            throw new ArgumentOutOfRangeException(nameof(options), "the bar is shorter than the grid");

        var quantised = Quantise(notes, options, out var grid, out double origin);
        int barUnits = options.BeatsPerBar * 4 * grid.Units / options.BeatUnit;
        var spelling = options.KeyFifths is int fifths ? SpellingOf(fifths, options.KeyMinor) : DetectKey(quantised, options, grid.Units);
        var parts = SplitParts(quantised, manualNames, options);
        int bars = Math.Max(1, parts.Count == 0 ? 1 : parts.Max(p => p.Bars(barUnits)));
        return new ScoreModel(options.Title, grid.Units, barUnits, bars, spelling.Fifths, spelling.Minor, options.BeatsPerBar, options.BeatUnit,
            options.Bpm, origin, parts.Select(p => ModelPart(p, bars, barUnits, grid, spelling)).ToList());
    }

    // ------------------------------------------------------------------ quantisation

    private readonly record struct GridNote(int Manual, int Pitch, int On, int Off);

    /// <summary>
    /// Times become quarters from the first attack; each beat then picks its grid (binary or
    /// ternary) and every start and end snaps to the grid of the beat it falls in.
    /// </summary>
    private static List<GridNote> Quantise(IReadOnlyList<NoteEvent> notes, ScoreOptions options, out Grid grid, out double origin)
    {
        grid = new Grid(options.Division);
        origin = 0;
        double quartersPerSecond = options.Bpm / 60.0;
        var raw = new List<(int Manual, int Pitch, double On, double Off)>(notes.Count);
        foreach (var n in notes)
        {
            if (n.OffSeconds <= n.OnSeconds && n.OffSeconds != 0) continue;
            raw.Add((n.Manual, n.MidiNote, n.OnSeconds * quartersPerSecond, Math.Max(n.OffSeconds, n.OnSeconds) * quartersPerSecond));
        }
        if (raw.Count == 0) return [];
        origin = options.KeepOrigin ? 0 : raw.Min(r => r.On);
        if (options.KeepOrigin && raw.Min(r => r.On) < 0) throw new ArgumentException("notes before time zero", nameof(notes));
        double shift = origin;
        for (int i = 0; i < raw.Count; i++) raw[i] = raw[i] with { On = raw[i].On - shift, Off = raw[i].Off - shift };

        // Thirds of a beat only make sense where the beat is a quarter (or a half) and the grid has no thirds already
        bool triplets = options.DetectTriplets && options.BeatUnit is 2 or 4 && options.Division % 3 != 0;
        if (triplets) MarkTernaryBeats(raw.Select(r => r.On), grid);

        var result = new List<GridNote>(raw.Count);
        foreach (var r in raw)
        {
            int on = grid.Snap(r.On), off = grid.Snap(r.Off);
            if (off <= on) off = on + grid.Step(r.On);
            result.Add(new GridNote(r.Manual, r.Pitch, on, off));
        }
        return result;
    }

    /// <summary>
    /// A beat is a triplet when its attacks sit clearly closer to thirds than to the binary grid:
    /// half the error at least, and off the binary grid by more than a quarter of a grid step in
    /// all, so a straight but slightly loose beat stays binary.
    /// </summary>
    private static void MarkTernaryBeats(IEnumerable<double> attacks, Grid grid)
    {
        var list = attacks.ToList();
        int beats = (int)Math.Ceiling(list.Max()) + 2;
        var binary = new double[beats];
        var ternary = new double[beats];
        foreach (double q in list)
        {
            int b = (int)Math.Floor(q + 1e-9);
            binary[b] += Error(q, grid.Division);
            ternary[b] += Error(q, 3);
        }
        var marks = new bool[beats];
        bool any = false;
        for (int b = 0; b < beats; b++)
        {
            marks[b] = ternary[b] < 0.5 * binary[b] && binary[b] >= 0.25 / grid.Division;
            any |= marks[b];
        }
        if (!any) return;
        grid.Ternary = marks;
        grid.Units = Lcm(grid.Division, 3);
    }

    private static double Error(double quarters, int perQuarter) =>
        Math.Abs(quarters * perQuarter - Math.Round(quarters * perQuarter)) / perQuarter;

    private static int Lcm(int a, int b)
    {
        int x = a, y = b;
        while (y != 0) (x, y) = (y, x % y);
        return a / x * b;
    }

    // ------------------------------------------------------------------ key

    /// <summary>
    /// Krumhansl-Schmuckler: the key whose profile correlates best with how long each pitch class
    /// sounds. A raised seventh in a minor key with flats keeps its sharp (D minor: C#, not Db).
    /// </summary>
    private static Spelling DetectKey(List<GridNote> notes, ScoreOptions options, int units)
    {
        var none = new Spelling(0, false, SharpSteps, SharpAlters);
        if (!options.DetectKey || notes.Count < MinNotesForKey) return none;
        var weights = new double[12];
        foreach (var n in notes) weights[((n.Pitch % 12) + 12) % 12] += n.Off - n.On;
        if (weights.Sum() < 4.0 * units) return none;

        double best = double.NegativeInfinity;
        int tonic = 0;
        bool minor = false;
        for (int t = 0; t < 12; t++)
            foreach (bool m in new[] { false, true })
            {
                double r = Correlation(weights, m ? MinorProfile : MajorProfile, t);
                if (r > best) { best = r; tonic = t; minor = m; }
            }

        return SpellingOf(minor ? MajorFifths[(tonic + 3) % 12] : MajorFifths[tonic], minor);
    }

    /// <summary>How each pitch class is written with this key signature.</summary>
    private static Spelling SpellingOf(int fifths, bool minor)
    {
        // The tonic of the major key with this signature; the relative minor is a minor third below
        int tonic = (((fifths * 7) % 12 + 12) % 12 + (minor ? 9 : 0)) % 12;
        var steps = (string[])(fifths < 0 ? FlatSteps : SharpSteps).Clone();
        var alters = (int[])(fifths < 0 ? FlatAlters : SharpAlters).Clone();
        if (minor && fifths < 0)
        {
            int leading = (tonic + 11) % 12;
            if (SharpAlters[leading] == 1) { steps[leading] = SharpSteps[leading]; alters[leading] = 1; }
        }
        return new Spelling(fifths, minor, steps, alters);
    }

    private static double Correlation(double[] weights, double[] profile, int tonic)
    {
        double mw = weights.Average(), mp = profile.Average();
        double num = 0, dw = 0, dp = 0;
        for (int pc = 0; pc < 12; pc++)
        {
            double a = weights[pc] - mw, b = profile[(pc - tonic + 12) % 12] - mp;
            num += a * b;
            dw += a * a;
            dp += b * b;
        }
        return dw == 0 ? double.NegativeInfinity : num / Math.Sqrt(dw * dp);
    }

    // ------------------------------------------------------------------ parts, staves and voices

    private static List<Part> SplitParts(List<GridNote> notes, IReadOnlyList<string> manualNames, ScoreOptions options)
    {
        var parts = new List<Part>();
        var manuals = notes.Select(n => n.Manual).Distinct().OrderBy(m => m).ToList();
        // Pedal last, the others in manual order
        foreach (int m in manuals.Where(m => m != options.PedalManual).Concat(manuals.Where(m => m == options.PedalManual)))
        {
            var own = notes.Where(n => n.Manual == m).OrderBy(n => n.On).ThenByDescending(n => n.Pitch).ToList();
            var part = new Part
            {
                Name = m >= 0 && m < manualNames.Count ? manualNames[m] : L.F("Manuale {0}", m + 1),
                Manual = m,
                Pedal = m == options.PedalManual,
            };
            // A manual with a real share of its notes on both sides of middle C is written on two staves (the organist's
            // grand staff), not squeezed into one clef with a pile of ledger lines
            double below = own.Count(n => n.Pitch < MiddleC) / (double)own.Count;
            bool written = options.WrittenStaves?.Contains(m) == true;
            bool grand = !written && (!part.Pedal && own.Max(n => n.Pitch) - own.Min(n => n.Pitch) > GrandStaffRange
                && own.Any(n => n.Pitch < MiddleC) && own.Any(n => n.Pitch >= MiddleC)
                || !part.Pedal && own.Max(n => n.Pitch) - own.Min(n => n.Pitch) >= GrandStaffMinRange && below is >= 0.2 and <= 0.8);
            if (grand)
            {
                var upper = new Staff { Bass = false, MaxVoices = MaxVoicesPerStaffOfTwo };
                var lower = new Staff { Bass = true, MaxVoices = MaxVoicesPerStaffOfTwo };
                foreach (var n in own) Place(n.Pitch < MiddleC ? lower : upper, n);
                part.Staves.Add(upper);
                part.Staves.Add(lower);
            }
            else
            {
                // A line alone goes in bass clef only when it lies mostly under G3 (a man's voice reads the treble one); the
                // left hand has the right one's treble staff above it, so its own is the bass as soon as it is mostly under middle C
                bool bass = part.Pedal || own.Average(n => n.Pitch) < SingleStaffBassBelow || options.LowerHands?.Contains(m) == true && below > 0.5;
                var staff = new Staff { Bass = bass, MaxVoices = MaxVoicesOneStaff };
                foreach (var n in own) Place(staff, n);
                part.Staves.Add(staff);
            }
            parts.Add(part);
        }
        return parts;
    }

    /// <summary>
    /// A note joins the chord that starts and ends with it; otherwise it goes to the free voice
    /// (its last chord has ended) whose last notes are closest in pitch, or opens a new voice up
    /// to the staff's limit. With every voice still sounding, the closest voice is cut short at
    /// this note (as if the player had let go) so nothing is lost.
    /// </summary>
    private static void Place(Staff staff, GridNote n)
    {
        foreach (var voice in staff.Voices)
        {
            var last = voice[^1];
            if (last.On == n.On && last.Off == n.Off)
            {
                if (!last.Pitches.Contains(n.Pitch)) last.Pitches.Add(n.Pitch);
                return;
            }
        }

        var free = staff.Voices.Where(v => v[^1].Off <= n.On).ToList();
        if (free.Count > 0)
        {
            Closest(free, n.Pitch).Add(NewChord(n));
            return;
        }
        if (staff.Voices.Count < staff.MaxVoices)
        {
            staff.Voices.Add([NewChord(n)]);
            return;
        }

        var target = Closest(staff.Voices, n.Pitch);
        var tail = target[^1];
        if (tail.On == n.On)
        {
            // Same start, different length: one chord, the first note's length wins
            if (!tail.Pitches.Contains(n.Pitch)) tail.Pitches.Add(n.Pitch);
            return;
        }
        tail.Off = n.On;
        target.Add(NewChord(n));
    }

    private static List<Chord> Closest(List<List<Chord>> voices, int pitch) =>
        voices.OrderBy(v => Math.Abs(v[^1].MeanPitch - pitch)).First();

    private static Chord NewChord(GridNote n) => new() { On = n.On, Off = n.Off, Pitches = { n.Pitch } };

    // ------------------------------------------------------------------ the model

    private static ScorePart ModelPart(Part part, int bars, int barUnits, Grid grid, Spelling spelling)
    {
        var staves = new List<ScoreStaff>();
        for (int s = 0; s < part.Staves.Count; s++)
        {
            int firstVoice = s == 0 ? 1 : 5; // MusicXML habit: voices 1-4 on the upper staff, 5-8 on the lower
            var voices = new List<ScoreVoice>();
            for (int v = 0; v < part.Staves[s].Voices.Count; v++)
            {
                var barList = new List<IReadOnlyList<ScoreElement>>(bars);
                for (int bar = 0; bar < bars; bar++) barList.Add(VoiceBar(part.Staves[s].Voices[v], bar, barUnits, grid, spelling));
                voices.Add(new ScoreVoice(firstVoice + v, barList));
            }
            staves.Add(new ScoreStaff(part.Staves[s].Bass, MarkAccidentals(voices, bars, spelling.Fifths)));
        }
        return new ScorePart(part.Name, part.Manual, part.Pedal, staves);
    }

    /// <summary>One voice of one bar: rests in the gaps, chords cut at the bar lines and tied.</summary>
    private static List<ScoreElement> VoiceBar(List<Chord> voice, int bar, int barUnits, Grid grid, Spelling spelling)
    {
        int barStart = bar * barUnits, barEnd = barStart + barUnits;
        int cursor = barStart;
        var result = new List<ScoreElement>();
        foreach (var chord in voice)
        {
            if (chord.Off <= barStart || chord.On >= barEnd) continue;
            int on = Math.Max(chord.On, barStart), off = Math.Min(chord.Off, barEnd);
            if (on > cursor) AddPieces(result, cursor, Pieces(cursor, on, grid), [], false, false);
            var pitches = chord.Pitches.OrderBy(p => p).Select(p => PitchOf(p, spelling)).ToList();
            AddPieces(result, on, Pieces(on, off, grid), pitches, chord.On < barStart, chord.Off > barEnd);
            cursor = off;
        }
        if (result.Count == 0)
            return [new ScoreElement(barStart, barUnits, "whole", 0, false, false, false, [], false, false, MeasureRest: true)];
        if (cursor < barEnd) AddPieces(result, cursor, Pieces(cursor, barEnd, grid), [], false, false);
        return result;
    }

    /// <summary>Written values one after the other from <paramref name="start"/>; a chord's values are tied together.</summary>
    private static void AddPieces(List<ScoreElement> into, int start, List<Piece> pieces, List<ScorePitch> pitches, bool tieFromBefore, bool tieToNext)
    {
        bool rest = pitches.Count == 0;
        for (int i = 0; i < pieces.Count; i++)
        {
            var piece = pieces[i];
            into.Add(new ScoreElement(start, piece.Units, piece.Type, piece.Dots, piece.Tuplet, piece.TupletStart, piece.TupletStop, pitches,
                TieStart: !rest && (tieToNext || i < pieces.Count - 1), TieStop: !rest && (tieFromBefore || i > 0), MeasureRest: false));
            start += piece.Units;
        }
    }

    private static ScorePitch PitchOf(int midi, Spelling spelling)
    {
        int pc = ((midi % 12) + 12) % 12;
        int alter = spelling.Alters[pc];
        // The octave belongs to the letter: Db4 and C#4 are the same key
        return new ScorePitch(midi, spelling.Steps[pc], alter, (midi - alter) / 12 - 1, Accidental.None);
    }

    /// <summary>
    /// The accidentals to print, staff by staff and bar by bar: a note whose alteration differs from what its line
    /// already means (the key signature, or an earlier note on that line in the same bar) shows a sharp, flat or natural,
    /// and from there on the line means that. A note tied from before shows none.
    /// </summary>
    private static List<ScoreVoice> MarkAccidentals(List<ScoreVoice> voices, int bars, int fifths)
    {
        var keyAlter = new int[7];
        const string sharpOrder = "FCGDAEB";
        for (int i = 0; i < Math.Min(7, Math.Abs(fifths)); i++)
            keyAlter["CDEFGAB".IndexOf(fifths > 0 ? sharpOrder[i] : sharpOrder[6 - i])] = Math.Sign(fifths);

        var bars2 = voices.Select(v => v.Bars.Select(b => b.ToList()).ToList()).ToList();
        var line = new Dictionary<int, int>();
        for (int bar = 0; bar < bars; bar++)
        {
            line.Clear();
            var order = new List<(int Voice, int Index)>();
            for (int v = 0; v < bars2.Count; v++)
                for (int i = 0; i < bars2[v][bar].Count; i++) order.Add((v, i));
            foreach (var (v, i) in order.OrderBy(x => bars2[x.Voice][bar][x.Index].Start).ThenBy(x => x.Voice))
            {
                var e = bars2[v][bar][i];
                if (e.IsRest) continue;
                var pitches = new List<ScorePitch>(e.Pitches.Count);
                foreach (var p in e.Pitches)
                {
                    int d = p.Diatonic;
                    int means = line.TryGetValue(d, out int a) ? a : keyAlter[((d % 7) + 7) % 7];
                    var shown = e.TieStop || p.Alter == means ? Accidental.None
                        : p.Alter == 0 ? Accidental.Natural : p.Alter > 0 ? Accidental.Sharp : Accidental.Flat;
                    line[d] = p.Alter;
                    pitches.Add(p with { Shown = shown });
                }
                bars2[v][bar][i] = e with { Pitches = pitches };
            }
        }
        return voices.Select((v, i) => v with { Bars = bars2[i] }).ToList();
    }

    /// <summary>
    /// The written values of a span: binary stretches split by <see cref="Decompose"/>, a ternary
    /// beat as triplet eighths and quarters (or one plain quarter when the span fills the beat).
    /// </summary>
    private static List<Piece> Pieces(int start, int end, Grid grid)
    {
        var pieces = new List<Piece>();
        int u = grid.Units, third = u / 3;
        int pos = start;
        while (pos < end)
        {
            int beat = pos / u;
            if (grid.IsTernary(beat))
            {
                int beatStart = beat * u, beatEnd = beatStart + u, segEnd = Math.Min(end, beatEnd);
                if (pos == beatStart && segEnd == beatEnd)
                {
                    pieces.Add(new Piece("quarter", 0, u, false, false, false));
                }
                else if ((pos - beatStart) % third != 0 || (segEnd - beatStart) % third != 0)
                {
                    // Not on the thirds (should not happen once snapped): plain values keep the bar whole
                    foreach (var (type, dots, length) in Decompose(segEnd - pos, u)) pieces.Add(new Piece(type, dots, length, false, false, false));
                }
                else
                {
                    for (int p = pos; p < segEnd;)
                    {
                        int length = segEnd - p >= 2 * third ? 2 * third : third;
                        pieces.Add(new Piece(length == third ? "eighth" : "quarter", 0, length, true, p == beatStart, p + length == beatEnd));
                        p += length;
                    }
                }
                pos = segEnd;
            }
            else
            {
                int stretchEnd = end;
                for (int b = beat + 1; b * u < end; b++)
                    if (grid.IsTernary(b)) { stretchEnd = b * u; break; }
                foreach (var (type, dots, length) in Decompose(stretchEnd - pos, u)) pieces.Add(new Piece(type, dots, length, false, false, false));
                pos = stretchEnd;
            }
        }
        return pieces;
    }

    /// <summary>
    /// Splits a length in grid units into written values (largest first, dotted when they fit),
    /// each as (type, dots, units). Lengths the grid cannot write exactly are not possible:
    /// every grid unit is a power-of-two fraction of a quarter when Division is one, otherwise
    /// the leftover is written as the smallest value the grid allows, repeated.
    /// </summary>
    internal static List<(string Type, int Dots, int Units)> Decompose(int units, int division)
    {
        var result = new List<(string, int, int)>();
        int remaining = units;
        while (remaining > 0)
        {
            bool found = false;
            foreach (var (name, q64) in Types)
            {
                // length of this type in grid units: q64/64 quarters * division
                for (int dots = 2; dots >= 0 && !found; dots--)
                {
                    long num = (long)q64 * division * (dots == 0 ? 4 : dots == 1 ? 6 : 7);
                    long den = 64L * 4;
                    if (num % den != 0) continue;
                    int length = (int)(num / den);
                    if (length <= 0 || length > remaining) continue;
                    result.Add((name, dots, length));
                    remaining -= length;
                    found = true;
                }
                if (found) break;
            }
            if (!found)
            {
                // Grid finer than a 64th or not a power of two: write the rest as the smallest writable value
                var smallest = Types.Select(t => ((long)t.Quarters64 * division) % 64 == 0 ? (int)((long)t.Quarters64 * division / 64) : 0)
                    .Where(l => l > 0).DefaultIfEmpty(1).Min();
                result.Add((Types[^1].Name, 0, Math.Min(smallest, remaining)));
                remaining -= Math.Min(smallest, remaining);
            }
        }
        return result;
    }
}
