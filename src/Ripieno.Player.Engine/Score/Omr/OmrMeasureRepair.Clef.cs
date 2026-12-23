using System.Globalization;
using System.Xml.Linq;

namespace Ripieno.Player.Engine.Score.Omr;

/// <summary>
/// The fourth repair (10 Nov 2026, «Nunc dimittis»): a clef read wrong at the start of a system. The bass
/// staff of the first system came out in treble clef an octave up, so tenor and bass sang two octaves and a sixth too
/// high (G6 for the B3 of the page) until the next system, where the clef was read right. A staff of a hymn keeps its
/// clef from one system to the next: when the clef changes exactly at a system start and the notes jump by more than an
/// octave with it, and reading the lines and spaces with the other clef puts them back where the rest of the staff
/// sings, the systems out of any voice's range (or the fewer ones) are read again with the clef of the others.
/// Positions on the staff are kept, so the notes are the ones printed; the key signature of the other systems applies.
/// </summary>
internal static partial class OmrMeasureRepair
{
    private const int LowestSung = 36, HighestSung = 84;   // C2..C6: nothing a choir or an organ staff holds lies outside

    private sealed record Clef(string Sign, int Line, int OctaveChange)
    {
        /// <summary>The note on the bottom line, counted in steps of the scale (C0 = 0).</summary>
        public int BottomLine => Sign switch
        {
            "F" => 3 * 7 + 3,
            "C" => 4 * 7,
            _ => 4 * 7 + 4,
        } - 2 * (Line - 1) + 7 * OctaveChange;

        public string Name => Sign switch { "F" => "basso", "C" => "do", _ => "violino" };
    }

    private sealed class ClefRun
    {
        public required Clef Clef;
        public readonly List<XElement> Measures = [];
        public List<int> Pitches = [];
        public double Median => Pitches.Count == 0 ? double.NaN : Pitches.OrderBy(p => p).ElementAt(Pitches.Count / 2);
        public int OutOfRange => Pitches.Count(p => p is < LowestSung or > HighestSung);
    }

    /// <summary>Reads again the systems whose clef was recognised wrong; returns (part index, first bar, last bar, clef name) of each.</summary>
    public static List<(int Part, int From, int To, string Clef)> Clefs(XElement root)
    {
        var done = new List<(int, int, int, string)>();
        int partIndex = -1;
        foreach (var part in root.Elements("part"))
        {
            partIndex++;
            if (part.Descendants("staves").Any(s => Int(s) > 1)) continue;   // one staff per part, as hymn books are read
            var runs = ClefRuns(part);
            if (runs == null || runs.Count < 2) continue;
            var clefs = runs.GroupBy(r => r.Clef).ToList();
            if (clefs.Count != 2) continue;
            // The clef to trust: the one whose notes stay in range; both in range, the one more systems agree on
            var ranked = clefs.OrderBy(g => g.Sum(r => r.OutOfRange) * 10 > g.Sum(r => r.Pitches.Count) ? 1 : 0).ThenByDescending(g => g.Sum(r => r.Measures.Count)).ToList();
            bool told = ranked[0].Sum(r => r.OutOfRange) * 10 <= ranked[0].Sum(r => r.Pitches.Count)
                && (ranked[1].Sum(r => r.OutOfRange) * 10 > ranked[1].Sum(r => r.Pitches.Count) || ranked[0].Sum(r => r.Measures.Count) > ranked[1].Sum(r => r.Measures.Count));
            if (!told) continue;
            var good = ranked[0].Key;
            var goodPitches = ranked[0].SelectMany(r => r.Pitches).OrderBy(p => p).ToList();
            if (goodPitches.Count == 0) continue;
            double sung = goodPitches[goodPitches.Count / 2];
            int shift = good.BottomLine - ranked[1].Key.BottomLine;
            int fifths = KeyOf(ranked[0].SelectMany(r => r.Measures)) ?? KeyOf(root.Elements("part").First().Elements("measure")) ?? 0;
            var measures = part.Elements("measure").ToList();
            foreach (var run in ranked[1])
            {
                if (run.Pitches.Count == 0 || Math.Abs(run.Median - sung) <= 12) continue;   // no jump: a real change of clef
                var again = run.Measures.SelectMany(m => m.Elements("note")).Select(n => Reread(n, shift, fifths, apply: false)).OfType<int>().OrderBy(p => p).ToList();
                if (again.Count == 0 || Math.Abs(again[again.Count / 2] - sung) > 7) continue;
                foreach (var measure in run.Measures)
                {
                    // An accidental holds for its line or space from where it is printed to the end of the bar: the notes
                    // are taken in the order they sound, whatever voice they are written in
                    var carried = new Dictionary<int, int>();
                    var read = new HashSet<XElement>();
                    foreach (var (head, _, _) in Heads(Segments(measure), null).OrderBy(h => h.Onset).ToList())
                        foreach (var note in head.ElementsAfterSelf("note").TakeWhile(n => n.Element("chord") != null).Prepend(head))
                            if (read.Add(note)) Reread(note, shift, fifths, apply: true, carried);
                    foreach (var grace in measure.Elements("note").Where(n => !read.Contains(n))) Reread(grace, shift, fifths, apply: true);
                }
                Restate(run.Measures[0], good, fifths);
                done.Add((partIndex, measures.IndexOf(run.Measures[0]) + 1, measures.IndexOf(run.Measures[^1]) + 1, good.Name));
            }
        }
        return done;
    }

    /// <summary>The part cut where its clef changes; null when a clef changes inside a system (music that really changes clef).</summary>
    private static List<ClefRun>? ClefRuns(XElement part)
    {
        var runs = new List<ClefRun>();
        foreach (var measure in part.Elements("measure"))
        {
            var stated = measure.Elements("attributes").Elements("clef").LastOrDefault();
            if (stated != null)
            {
                var clef = new Clef(stated.Element("sign")?.Value ?? "G", Int(stated.Element("line")) is > 0 and var l ? l : 2, Int(stated.Element("clef-octave-change")));
                if (runs.Count == 0 || clef != runs[^1].Clef)
                {
                    bool systemStart = runs.Count == 0 || measure.Element("print") is { } print
                        && (print.Element("system-layout") != null || (string?)print.Attribute("new-system") == "yes" || (string?)print.Attribute("new-page") == "yes");
                    if (!systemStart) return null;
                    runs.Add(new ClefRun { Clef = clef });
                }
            }
            if (runs.Count == 0) runs.Add(new ClefRun { Clef = new Clef("G", 2, 0) });
            runs[^1].Measures.Add(measure);
            runs[^1].Pitches.AddRange(measure.Elements("note").Select(Midi).OfType<int>());
        }
        return runs;
    }

    private static int? KeyOf(IEnumerable<XElement> measures) =>
        measures.Elements("attributes").Elements("key").Elements("fifths").Select(f => (int?)Int(f)).FirstOrDefault();

    private const string Steps = "CDEFGAB";
    private static readonly int[] Semitones = [0, 2, 4, 5, 7, 9, 11];
    private const string SharpOrder = "FCGDAEB";

    private static int? Midi(XElement note)
    {
        if (note.Element("pitch") is not { } pitch) return null;
        int step = Steps.IndexOf(pitch.Element("step")?.Value ?? "C", StringComparison.Ordinal);
        return step < 0 ? null : 12 * (Int(pitch.Element("octave")) + 1) + Semitones[step] + Int(pitch.Element("alter"));
    }

    /// <summary>
    /// The note on the same line or space under the other clef. Its alteration: the accidental printed before it, else one
    /// printed earlier in the bar on that line or space, else the key signature. Returns the new MIDI pitch (null for a rest).
    /// </summary>
    private static int? Reread(XElement note, int shift, int fifths, bool apply, Dictionary<int, int>? carried = null)
    {
        if (note.Element("pitch") is not { } pitch) return null;
        int step = Steps.IndexOf(pitch.Element("step")?.Value ?? "C", StringComparison.Ordinal);
        if (step < 0) return null;
        int place = Int(pitch.Element("octave")) * 7 + step + shift;
        if (place < 0) return null;
        int newStep = place % 7, octave = place / 7;
        int alter;
        if (note.Element("accidental") != null)
        {
            alter = Int(pitch.Element("alter"));
            if (carried != null) carried[place] = alter;
        }
        else if (carried != null && carried.TryGetValue(place, out int held)) alter = held;
        else alter = fifths > 0 && SharpOrder.IndexOf(Steps[newStep]) < fifths ? 1 : fifths < 0 && 6 - SharpOrder.IndexOf(Steps[newStep]) < -fifths ? -1 : 0;
        if (apply)
        {
            pitch.Element("step")!.Value = Steps[newStep].ToString();
            pitch.Element("alter")?.Remove();
            if (alter != 0) pitch.Element("step")!.AddAfterSelf(new XElement("alter", alter.ToString(CultureInfo.InvariantCulture)));
            if (pitch.Element("octave") is { } o) o.Value = octave.ToString(CultureInfo.InvariantCulture);
        }
        return 12 * (octave + 1) + Semitones[newStep] + alter;
    }

    /// <summary>The first bar of the system says the clef (and the key) it is now read with.</summary>
    private static void Restate(XElement measure, Clef clef, int fifths)
    {
        var attributes = measure.Element("attributes");
        if (attributes == null) measure.AddFirst(attributes = new XElement("attributes"));
        var stated = attributes.Elements("clef").LastOrDefault();
        if (stated == null) attributes.Add(stated = new XElement("clef"));
        stated.ReplaceNodes(new XElement("sign", clef.Sign), new XElement("line", clef.Line.ToString(CultureInfo.InvariantCulture)),
            clef.OctaveChange == 0 ? null : new XElement("clef-octave-change", clef.OctaveChange.ToString(CultureInfo.InvariantCulture)));
        if (attributes.Element("key") is { } key) key.ReplaceNodes(new XElement("fifths", fifths.ToString(CultureInfo.InvariantCulture)));
        else
        {
            var made = new XElement("key", new XElement("fifths", fifths.ToString(CultureInfo.InvariantCulture)));
            if (attributes.Element("divisions") is { } divisions) divisions.AddAfterSelf(made);
            else attributes.AddFirst(made);
        }
    }
}
