using System.Globalization;
using System.Xml.Linq;

namespace Ripieno.Reader;

/// <summary>The notes of one stem (or one whole note): they sound together, in one voice of their staff.</summary>
internal sealed class Chord
{
    public double X;
    /// <summary>1 = stems up (or whole notes), 2 = stems down.</summary>
    public int Voice;
    /// <summary>The voice its stem tells (kept when a staff with one line of notes is made one voice).</summary>
    public int Stemmed;
    public List<Head> Heads = [];
    /// <summary>A rest: it takes its time in the voice and sounds nothing.</summary>
    public bool IsRest => Heads.Count == 0;
    /// <summary>The length as read from the page, in quarters.</summary>
    public double Read;
    /// <summary>The length the bar gives it (the read one unless the other voices say otherwise).</summary>
    public double Quarters;
    /// <summary>When it begins, in quarters from the start of its bar.</summary>
    public double Onset;
    /// <summary>The column of the bar it stands in (chords of every staff at the same place begin together).</summary>
    public int Column;
    /// <summary>
    /// One of the notes of a tuplet: how many of them are played (the figure printed: 3, 2 or 4; 0 = no tuplet) in the
    /// time of how many of the value printed (three in the time of two: its length is two thirds of the value printed).
    /// </summary>
    public int Tuplet, TupletOf;
    /// <summary>A rest drawn as a block hanging from a line, beside notes: a whole-note rest if the bar has room for it.</summary>
    public bool Block;
}

/// <summary>One bar of the piece: for every staff of the system its chords, voice by voice.</summary>
internal sealed class Bar
{
    public List<Chord>[] Staves = [];
    /// <summary>
    /// The clef each staff shows at the start of this bar's system ('\0' = a part this system does not print). A page
    /// holds versions of one song for other voices («3 voci pari» after «4 voci dispari»), and a part may change clef
    /// for a line: the notes are named by the clef of their own system, not by the one most systems show.
    /// </summary>
    public char[] Clefs = [];
    /// <summary>
    /// The key signature of each staff in this bar's system (int.MinValue = a part this system does not print). The
    /// staves of a system are in one key: a staff read with a flat more or less (a courtesy natural in brackets, the
    /// flat of its first note) takes the key most staves of its system show.
    /// </summary>
    public int[] Fifths = [];
    public double Length;
    /// <summary>What was changed to make the bar add up, in words.</summary>
    public List<string> Repairs = [];
    /// <summary>Where it is printed: page and system (0-based), first and last column, and the page's interline.</summary>
    public int Page, System, Interline;
    public double Left, Right;
    /// <summary>A chord was cut short to fit, to a length no misreading explains.</summary>
    public bool Cut;
    /// <summary>A bar of a psalm tone: no metre, the voices move together and a column lasts as long as its shortest note.</summary>
    public bool Free;
    /// <summary>Its length is what its only voice adds up to, in a piece without metre: nothing to check it against.</summary>
    public bool Unchecked;
    /// <summary>A repeat begins with this bar (|:), ends with it (:|).</summary>
    public bool RepeatStart, RepeatEnd;
    /// <summary>The first ending «1.» begins with this bar, the second «2.» begins with it (0: neither).</summary>
    public int EndingStart;
    /// <summary>The first ending ends with this bar (at the :|), the second ends with it.</summary>
    public int EndingStop;

    /// <summary>Whether a voice does not fill the bar from its first chord to the end: the sign of a note read wrong.</summary>
    public bool IsOdd
    {
        get
        {
            if (Cut) return true;
            List<(int Staff, List<Chord> Chords)> gapped = [], voices = [];
            for (int s = 0; s < Staves.Length; s++)
                foreach (var v in Staves[s].GroupBy(c => c.Voice))
                {
                    var chords = v.OrderBy(c => c.Onset).ToList();
                    voices.Add((s, chords));
                    bool gap = false;
                    for (int i = 0; i < chords.Count; i++)
                    {
                        double next = i + 1 < chords.Count ? chords[i + 1].Onset : Length;
                        if (chords[i].Onset + chords[i].Quarters > next + 0.01) return true;
                        gap |= chords[i].Onset + chords[i].Quarters < next - 0.01;
                    }
                    if (gap) gapped.Add((s, chords));
                }
            // An inner voice of a keyboard score passes from one staff to the other (a slanted line shows its way): on
            // each staff it is silent, with no rest, just while it sounds on the other. A voice with a silence and a
            // voice of the neighbouring staff that together fill the bar, one going on just where the other stops
            // (and near the note the other left, a fifth away at most: a voice goes on, it does not leap to the bass.
            // Further away it is a note missed on one staff beside a voice that enters late on the other)
            // Two voices of a staff that fall silent together (one rest printed for both) may go on as one line, on a
            // single stem: the voice that ends with that shared rest while the other fills the bar after it has joined it
            bool Joins((int Staff, List<Chord> Chords) g) => g.Chords[^1] is { IsRest: true } last
                && Enumerable.Range(0, g.Chords.Count - 1).All(i => g.Chords[i].Onset + g.Chords[i].Quarters >= g.Chords[i + 1].Onset - 0.01)
                && voices.Any(o => o.Staff == g.Staff && o.Chords != g.Chords && !gapped.Contains(o)
                    && o.Chords.FindIndex(c => c.IsRest && c.X == last.X) is >= 0 and var at && at + 1 < o.Chords.Count);
            return gapped.Any(g => !Joins(g) && !voices.Any(o => Math.Abs(o.Staff - g.Staff) == 1 && (Passes(g, o) || Carries(g, o))));
        }
    }

    /// <summary>
    /// A line of the lower staff that goes up into the chords of the upper one (a slanted line shows its way, p183 b2
    /// b6): while it is silent on its own staff it sounds as one more head on the stems of a voice there - that voice
    /// is a chord of two heads just while this one is silent (or one head, where the two meet on a unison), and a
    /// single line everywhere else. It may leap there from far below: the bass of a hymn that takes up the tenor.
    /// </summary>
    private bool Carries((int Staff, List<Chord> Chords) a, (int Staff, List<Chord> Chords) b)
    {
        var gaps = new List<(double From, double To)>();
        for (int i = 0; i < a.Chords.Count; i++)
        {
            double end = a.Chords[i].Onset + a.Chords[i].Quarters, next = i + 1 < a.Chords.Count ? a.Chords[i + 1].Onset : Length;
            if (end < next - 0.01) gaps.Add((end, next));
        }
        bool Inside(Chord c, (double From, double To) gap) => c.Onset > gap.From - 0.01 && c.Onset + c.Quarters < gap.To + 0.01;
        return gaps.Count > 0 && gaps.All(gap =>
                b.Chords.Any(c => Math.Abs(c.Onset - gap.From) < 0.01) && b.Chords.Any(c => Math.Abs(c.Onset + c.Quarters - gap.To) < 0.01)
                && b.Chords.Where(c => Inside(c, gap)).All(c => !c.IsRest) && b.Chords.Any(c => Inside(c, gap) && c.Heads.Count >= 2))
            && b.Chords.Where(c => !gaps.Any(gap => Inside(c, gap))).All(c => c.Heads.Count <= 1);
    }

    private bool Passes((int Staff, List<Chord> Chords) a, (int Staff, List<Chord> Chords) b)
    {
        // (the place of a head counted in steps from one note for both clefs)
        IEnumerable<int> Places(Chord c) => c.Heads.Select(h =>
            ((h.Clef != '\0' ? h.Clef : (a.Chords.Contains(c) ? a.Staff : b.Staff) is var s && s < Clefs.Length ? Clefs[s] : '\0') is var clef && Piece.BottomLine(clef) is >= 0 and var bottom ? bottom : 1000) + h.Step);
        var all = a.Chords.Concat(b.Chords).OrderBy(c => c.Onset).ToList();
        int turns = 0;
        for (int i = 0; i < all.Count; i++)
        {
            double next = i + 1 < all.Count ? all[i + 1].Onset : Length;
            if (Math.Abs(all[i].Onset + all[i].Quarters - next) > 0.01) return false;
            if (i == 0 || a.Chords.Contains(all[i]) == a.Chords.Contains(all[i - 1])) continue;
            // (a rest before the voice goes over to the other staff: the note it left is the one before the rest, p124 b5)
            var left = all[i - 1].IsRest && i >= 2 && !all[i - 2].IsRest && a.Chords.Contains(all[i - 2]) == a.Chords.Contains(all[i - 1]) ? all[i - 2] : all[i - 1];
            if (all[i].IsRest || left.IsRest || !Places(all[i]).Any(p => Places(left).Any(q => Math.Abs(p - q) <= 4))) return false;
            turns++;
        }
        return turns >= 1;
    }
}

/// <summary>
/// The piece put together from what was read on its pages: bars, voices, when each chord begins. This is where the
/// reading is checked against the music: chords printed one above the other begin together, a voice fills its bar.
/// A length read wrong (a flag missed, a letter taken for a flag) shows as a voice that disagrees with the others and
/// is put right from them - the page is read as a musician reads it, not sign by sign.
/// </summary>
internal sealed class Piece
{
    public List<Bar> Bars = [];
    public List<char> Clefs = [];
    /// <summary>The staves (0-based) whose treble clef carries a figure 8 under it in most systems: the tenor, an octave lower than written.</summary>
    public HashSet<int> OctaveLower = [];
    /// <summary>The key signature of every staff (a transposing instrument has its own).</summary>
    public List<int> Fifths = [];

    /// <summary>
    /// The semitones a staff sounds away from what is written, staff by staff: -2 for an instrument in B flat (a
    /// trumpet, a clarinet over the choir), told by its key signature - two fifths sharper than the key every other
    /// staff of the piece agrees on. 0 = sounds as written.
    /// </summary>
    public int Transposed(int staff)
    {
        if (staff >= Fifths.Count || Fifths.Count < 3 || (staff < Clefs.Count && Clefs[staff] != 'G')) return 0;
        var others = Fifths.Where((_, n) => n != staff && Fifths[n] != Fifths[staff]).ToList();
        if (others.Count < 2 || others.Distinct().Count() > 1 || others.Count * 2 < Fifths.Count) return 0;
        return Fifths[staff] - others[0] == 2 ? -2 : 0;
    }
    /// <summary>Quarters in a full bar: what most voices of most bars add up to.</summary>
    public double BarLength;
    /// <summary>The lower figure of the time signature, as most staves show it; 0 when none was read.</summary>
    public int BeatType;
    /// <summary>The staves (0-based, in a full system) that are the upper staff of a keyboard: braced to the next one in most systems.</summary>
    public HashSet<int> Keyboards = [];

    /// <summary>The parts of the piece: each a staff, or the two staves of a keyboard.</summary>
    internal List<(int First, int Count)> Parts()
    {
        var parts = new List<(int First, int Count)>();
        for (int p = 0; p < Clefs.Count; p++)
        {
            bool keyboard = Keyboards.Contains(p) && p + 1 < Clefs.Count;
            parts.Add((p, keyboard ? 2 : 1));
            if (keyboard) p++;
        }
        return parts;
    }
    /// <summary>The clef of a staff in a bar: the one its system shows, else the piece's own.</summary>
    internal char ClefOf(Bar bar, int staff) =>
        staff < bar.Clefs.Length && bar.Clefs[staff] != '\0' ? bar.Clefs[staff] : staff < Clefs.Count ? Clefs[staff] : 'G';

    /// <summary>The key signature of a staff in a bar: the one its system shows, else the piece's own.</summary>
    internal int FifthsOf(Bar bar, int staff) =>
        staff < bar.Fifths.Length && bar.Fifths[staff] != int.MinValue ? bar.Fifths[staff] : staff < Fifths.Count ? Fifths[staff] : 0;

    /// <summary>
    /// The key of every part in a system that begins at part <paramref name="shift"/>: what most of its staves show
    /// (when they are split, what the piece shows most: <paramref name="votes"/>); a transposing instrument keeps its own.
    /// A change of key is printed on every staff: where the staves of a system do not agree some of them were misread
    /// (flats run together count one for three), and of the keys they show the one the piece shows most is taken,
    /// even against most of the system's staves.
    /// </summary>
    internal int[] KeysOf(SystemReading system, int shift, Dictionary<int, int> votes) =>
        KeysOf(system, [.. Enumerable.Range(shift, system.Staves.Count)], votes);

    /// <summary>The same for a system whose staves are laid on the piece's staves <paramref name="map"/> (<see cref="StavesOf"/>).</summary>
    internal int[] KeysOf(SystemReading system, int[] map, Dictionary<int, int> votes)
    {
        int key = system.Staves.Where((_, n) => Transposed(map[n]) == 0).GroupBy(f => f.Fifths)
            .OrderByDescending(g => votes.GetValueOrDefault(g.Key)).ThenByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
        var keys = Enumerable.Repeat(int.MinValue, map.Max() + 1).ToArray();
        foreach (int p in map) keys[p] = Transposed(p) != 0 ? Fifths[p] : key;
        return keys;
    }

    /// <summary>The clef a head is named by: its own when a clef is printed before it inside its bar, else the bar's.</summary>
    internal char ClefOf(Bar bar, int staff, Head head) => head.Clef != '\0' ? head.Clef : ClefOf(bar, staff);

    /// <summary>A clef as MusicXML says it; <paramref name="number"/> is the staff of a keyboard part, 0 for a part of one staff.</summary>
    private static XElement ClefElement(char clef, int number, bool octaveLower = false)
    {
        var element = new XElement("clef", new XElement("sign", clef is 'A' or 'T' ? "C" : clef.ToString()), new XElement("line", clef switch { 'G' => 2, 'A' => 3, _ => 4 }));
        if (octaveLower && clef == 'G') element.Add(new XElement("clef-octave-change", -1));
        if (number > 0) element.Add(new XAttribute("number", number));
        return element;
    }

    /// <summary>Two metres at once (a choir in 3/4 over an organ in 9/8) were seen in two bars or more.</summary>
    private bool _twoMetres;

    /// <summary>A time signature is printed somewhere: the bars have one length. Without it every bar is as long as its notes say.</summary>
    public bool Metered => BeatType > 0;

    /// <summary>
    /// The part the first staff of a system belongs to. A system with every staff begins at the first part; one with
    /// fewer is laid where its clefs agree with the parts' own - as low as it can when it has several staves (the
    /// keyboard is at the bottom), as high as it can when it is a single line (the voice).
    /// </summary>
    internal int PartOf(SystemReading system)
    {
        int room = Clefs.Count - system.Staves.Count;
        if (room <= 0) return 0;
        var shifts = Enumerable.Range(0, room + 1).OrderByDescending(k => system.Staves.Where((s, n) => s.Clef == Clefs[k + n]).Count());
        return (system.Staves.Count == 1 ? shifts.ThenBy(k => k) : shifts.ThenByDescending(k => k)).First();
    }

    /// <summary>
    /// The staff of the piece each staff of a system stands for (0-based, top to bottom). Usually the slice of
    /// <see cref="PartOf"/>. 21 Dec 2026, «Cantico dell'agnello» (Frisina): systems of Solo + organ between systems of
    /// S, C, T, B + organ; the slice put the Solo on the alto and the organ's two staves on tenor and bass, the organ part
    /// stayed empty in 12 bars of 16. So when the slice puts a braced pair of the system off the keyboard of the piece,
    /// the staves are laid one by one: a braced pair on a keyboard (the lowest first), every other staff on the part whose
    /// clef (with its 8) it shows, in order from the top; the parts left out are silent there. Pages the slice already
    /// laid right are not touched. Book bench 22 Dec 2026 (libro-157): 55 bars of p083 p084 p121 p211 p219 p257 p265 move, all
    /// to the right parts (organ on the organ, the solo on the first staff), no note changes.
    /// </summary>
    internal int[] StavesOf(SystemReading system)
    {
        int shift = PartOf(system);
        int[] slice = [.. Enumerable.Range(shift, system.Staves.Count)];
        if (system.Staves.Count >= Clefs.Count || Keyboards.Count == 0) return slice;
        var pairs = system.Braces.Where(n => n >= 0 && n + 1 < system.Staves.Count).Distinct().ToList();
        if (pairs.Count == 0 || pairs.All(n => slice[n] < Clefs.Count && Keyboards.Contains(slice[n]))) return slice;
        var map = Enumerable.Repeat(-1, system.Staves.Count).ToArray();
        var keyboards = Keyboards.OrderByDescending(k => k).ToList();
        foreach (int n in pairs.OrderByDescending(n => n))
        {
            if (keyboards.Count == 0 || map[n] >= 0 || map[n + 1] >= 0) return slice;
            (map[n], map[n + 1]) = (keyboards[0], keyboards[0] + 1);
            keyboards.RemoveAt(0);
        }
        var free = Enumerable.Range(0, Clefs.Count).Where(p => !Keyboards.Contains(p) && !Keyboards.Contains(p - 1)).ToList();
        int after = -1;
        for (int n = 0; n < map.Length; n++)
        {
            if (map[n] >= 0) { after = Math.Max(after, map[n]); continue; }
            var staff = system.Staves[n];
            int pick = free.Where(p => p > after)
                .OrderByDescending(p => (staff.Clef == Clefs[p] ? 2 : 0) + (staff.OctaveLower == OctaveLower.Contains(p) ? 1 : 0))
                .ThenBy(p => p).DefaultIfEmpty(-1).First();
            if (pick < 0) return slice;
            (map[n], after) = (pick, pick);
            free.Remove(pick);
        }
        for (int n = 1; n < map.Length; n++)
            if (map[n] <= map[n - 1]) return slice;   // the staves keep their order top to bottom, else the slice
        return map;
    }

    public static Piece From(IEnumerable<PageReading> pages)
    {
        var piece = new Piece();
        var all = pages.ToList();
        piece.BeatType = all.SelectMany(p => p.Systems).SelectMany(s => s.Staves).Where(f => f.BeatType > 0).GroupBy(f => f.BeatType)
            .OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
        // Clef and key of every staff: what most systems show (one clef read wrong does not turn the staff)
        int staves = all.SelectMany(p => p.Systems).Select(s => s.Staves.Count).DefaultIfEmpty(0).Max();
        for (int n = 0; n < staves; n++)
        {
            var seen = all.SelectMany(p => p.Systems).Where(s => s.Staves.Count == staves).Select(s => s.Staves[n]).ToList();
            piece.Clefs.Add(seen.GroupBy(s => s.Clef).OrderByDescending(g => g.Count()).First().Key);
            if (piece.Clefs[n] == 'G' && seen.Count(s => s.OctaveLower) * 2 > seen.Count) piece.OctaveLower.Add(n);
            piece.Fifths.Add(seen.GroupBy(s => s.Fifths).OrderByDescending(g => g.Count()).ThenByDescending(g => Math.Abs(g.Key)).First().Key);
        }
        var complete = all.SelectMany(p => p.Systems).Where(s => s.Staves.Count == staves).ToList();
        for (int n = 0; n + 1 < staves; n++)
            if (complete.Count(s => s.Braces.Contains(n)) * 2 > complete.Count && !piece.Keyboards.Contains(n - 1)) piece.Keyboards.Add(n);
        var systemOf = new Dictionary<Bar, SystemReading>();
        var bareThrees = new List<(Bar Bar, List<Chord> Staff, double X)>();   // figures 3 that stand alone: triplets if the music agrees
        var keyVotes = all.SelectMany(p => p.Systems).SelectMany(s => s.Staves).GroupBy(f => f.Fifths).ToDictionary(g => g.Key, g => g.Count());
        foreach (var page in all)
            foreach (var system in page.Systems)
            {
                int inter = page.Interline;
                double left = system.Staves.Min(s => s.Staff.Left);
                var edges = system.Bars.Where(x => x > left + 3 * inter).ToList();
                double right = system.Staves.Max(s => s.Staff.Right);
                var bars = Enumerable.Range(0, edges.Count + 1).Select(k => new Bar
                {
                    Staves = system.Staves.Select(_ => new List<Chord>()).ToArray(),
                    Clefs = system.Staves.Select(f => f.Clef).ToArray(),
                    Page = all.IndexOf(page), System = page.Systems.IndexOf(system), Interline = inter, Free = system.Chant,
                    Left = k == 0 ? left : edges[k - 1], Right = k < edges.Count ? edges[k] : right,
                }).ToList();
                for (int n = 0; n < system.Staves.Count; n++)
                {
                    var staff = system.Staves[n];
                    // Stemless heads one over the other are one chord: gathered by nearness (fixed slots of the page
                    // split two whole notes one pixel apart when a slot's edge fell between them)
                    var slot = new Dictionary<Head, int>();
                    // (so are two breves a second apart, side by side with a wall between them: two interlines from each
                    // other, nearer than two notes that follow one another are ever printed, p172 b18)
                    double slotStart = double.MinValue;
                    Head? before = null;
                    foreach (var h in staff.Heads.Where(h => h.Stem == null).OrderBy(h => h.X))
                    {
                        bool second = before != null && h.Void && before.Void && Math.Abs(h.Step - before.Step) == 1 && h.X - before.X < 2.1 * inter;
                        if (h.X - slotStart > 0.7 * inter && !second) slotStart = h.X;
                        slot[h] = (int)slotStart;
                        before = h;
                    }
                    foreach (var group in staff.Heads.GroupBy(h => h.Stem != null ? (object)h.Stem : slot[h]))
                    {
                        var heads = group.OrderByDescending(h => h.Step).ToList();
                        var first = heads[0];
                        // (the upper head of a second on a stem up is pushed to the right of the stem, a head's width
                        // out of the column: the chord stands where its other heads are, p218 b15. With the stem down
                        // the head pushed aside is on the left, and engravers set the column by either head: halfway)
                        double x = heads.Where(h => !(h.Aside && h.Up)).DefaultIfEmpty(heads[0]).Average(h => h.X);
                        var chord = new Chord { X = x, Voice = first.Stem == null || first.Up ? 1 : 2, Heads = heads, Read = heads.Min(h => h.Quarters) };
                        chord.Quarters = chord.Read;
                        bars[edges.Count(e => e < x)].Staves[n].Add(chord);
                    }
                    // A clef printed inside the line: a bar is read in the clef that holds at its first note (at its
                    // end when it has none), and the notes after a clef printed inside the bar carry that clef themselves
                    if (staff.ClefChanges.Count > 0)
                        foreach (var bar in bars)
                        {
                            var chords = bar.Staves[n];
                            bar.Clefs[n] = staff.ClefAt(chords.Count > 0 ? chords.Min(c => c.X) : bar.Right);
                            foreach (var head in chords.SelectMany(c => c.Heads))
                                if (staff.ClefAt(head.X) != bar.Clefs[n]) head.Clef = staff.ClefAt(head.X);
                        }
                    // Two whole notes side by side on one line or space are the unison of the two voices: the second
                    // begins with the first
                    foreach (var bar in bars)
                    {
                        var wholes = bar.Staves[n].Where(c => c.Heads.Count == 1 && c.Heads[0].Void && c.Heads[0].Stem == null).OrderBy(c => c.X).ToList();
                        for (int i = 0; i + 1 < wholes.Count; i++)
                            if (wholes[i].Voice == 1 && wholes[i + 1].X - wholes[i].X < 2.4 * inter && wholes[i + 1].Heads[0].Step == wholes[i].Heads[0].Step)
                            {
                                wholes[i + 1].Voice = 2;
                                wholes[i + 1].X = wholes[i].X;
                            }
                    }
                    // A rest goes with the voice that is silent there: the upper one when it stands high in the staff
                    foreach (var rest in staff.Rests.Where(r => r.Quarters > 0))
                    {
                        var bar = bars[edges.Count(e => e < rest.X)].Staves[n];
                        bool two = bar.Any(c => c.Voice == 1) && bar.Any(c => c.Voice == 2);
                        int voice = !two ? bar.Select(c => c.Voice).DefaultIfEmpty(1).First() : staff.Staff.Step(rest.X, rest.Y) >= 4 ? 1 : 2;
                        // (never the voice that has a note in the rest's own column: there it is the other one that is silent)
                        bool Sounds(int v) => bar.Any(c => !c.IsRest && c.Voice == v && Math.Abs(c.X - rest.X) < 0.9 * inter);
                        bool Stemmed(int v) => bar.Any(c => !c.IsRest && c.Voice == v && Math.Abs(c.X - rest.X) < 0.9 * inter && c.Heads.Any(h => h.Stem != null));
                        if (two && Sounds(voice) && !Sounds(3 - voice)) voice = 3 - voice;
                        // (so with one voice only: a rest right over or under a note is the silence of a second voice - out of
                        // the staff, or only moved from the middle of it when the note has a stem to tell its voice: a whole
                        // note has none, and the rest printed over it is the upper voice's - or in the very column of a note on a stem)
                        else if (!two && Sounds(voice) && (Math.Abs(staff.Staff.Step(rest.X, rest.Y) - 4) > (Stemmed(voice) ? 1.4 : 4.5)
                            || bar.Any(c => !c.IsRest && c.Heads.Any(h => h.Stem != null) && Math.Abs(c.X - rest.X) < 0.6 * inter))) voice = 3 - voice;
                        bar.Add(new Chord { X = rest.X, Voice = voice, Read = rest.Quarters, Quarters = rest.Quarters });
                        // Two voices silent together share one rest: it is printed once, for both
                        bool alone = !staff.Rests.Any(r => r != rest && Math.Abs(r.X - rest.X) < 1.5 * inter)
                            && !bar.Any(c => !c.IsRest && c.Voice != voice && Math.Abs(c.X - rest.X) < 1.5 * inter);
                        // (not when the other voice still sounds there: its note before the rest began with this
                        // voice's and is the longer of the two)
                        Chord? Before(int v) => bar.Where(c => !c.IsRest && c.Voice == v && c.X < rest.X).MaxBy(c => c.X);
                        // (or began well after it, in a later column, and is no shorter)
                        bool held = Before(voice) is { } mine && Before(3 - voice) is { } theirs
                            && (Math.Abs(mine.X - theirs.X) < 0.9 * inter ? theirs.Read > mine.Read + 0.01 : theirs.X > mine.X + 2.2 * inter && theirs.Read > mine.Read - 0.01
                                // (with no rest of this voice between its note and this rest: then the other's note may be over too)
                                && !staff.Rests.Any(r => r != rest && r.Quarters > 0 && r.X > mine.X && r.X < rest.X - 1.5 * inter));
                        if (two && alone && !held) bar.Add(new Chord { X = rest.X, Voice = 3 - voice, Read = rest.Quarters, Quarters = rest.Quarters });
                    }
                    // The block that hangs from a line is the rest of a whole bar, and counts nothing - but in a bar
                    // longer than a whole note it also stands beside notes, as a rest of four quarters. Kept beside the
                    // notes of its staff until the length of the piece's bars is known
                    foreach (var rest in staff.Rests.Where(r => r.Quarters == 0))
                    {
                        var bar = bars[edges.Count(e => e < rest.X)].Staves[n];
                        var voices = bar.Where(c => !c.IsRest).Select(c => c.Voice).Distinct().ToList();
                        if (voices.Count == 0) continue;
                        int voice = voices.Count == 1 ? voices[0] : staff.Staff.Step(rest.X, rest.Y) >= 4 ? 1 : 2;
                        bar.Add(new Chord { X = rest.X, Voice = voice, Read = 4, Quarters = 4, Block = true });
                    }
                }
                foreach (var (x, forward) in system.Repeats)
                {
                    // The dots of |: stand inside the bar that begins the repeat, those of :| inside the one that ends it
                    // (at the end of a staff, past its last bar line: then it is the last bar with notes)
                    var full = bars.Where(b => b.Staves.Any(s => s.Count > 0)).ToList();
                    var bar = forward ? full.FirstOrDefault(b => b.Right > x) : full.LastOrDefault(b => b.Left < x);
                    if (bar == null) continue;
                    if (forward) bar.RepeatStart = true; else bar.RepeatEnd = true;
                }
                // The endings: the bracket that ends at the :| is the first, the one that begins right after it the second
                var playing = bars.Where(b => b.Staves.Any(s => s.Count > 0)).ToList();
                foreach (var (eLeft, eRight) in system.Endings.OrderBy(e => e.Left))
                {
                    var end = playing.FirstOrDefault(b => b.RepeatEnd && b.Right >= eLeft && Math.Abs(b.Right - eRight) < 2 * inter);
                    var first = playing.FirstOrDefault(b => b.Right > eLeft + inter);
                    if (end != null && first != null && first.Left <= end.Left + 0.5 * inter)
                    {
                        first.EndingStart = 1;
                        end.EndingStop = 1;
                        continue;
                    }
                    var after = playing.FirstOrDefault(b => b.Left >= eLeft - 2 * inter && b.Left <= eLeft + inter);
                    int i = after == null ? -1 : playing.IndexOf(after);
                    if (i > 0 && playing[i - 1].EndingStop == 1)
                    {
                        after!.EndingStart = 2;
                        (playing.LastOrDefault(b => b.Left < eRight - inter) ?? after).EndingStop = 2;
                    }
                }
                Ties(system, bars, inter);
                foreach (var bar in bars.Where(b => b.Staves.Any(s => s.Count > 0)))
                {
                    foreach (var s in bar.Staves) s.Sort((a, b) => a.X.CompareTo(b.X));
                    Columns(bar, inter);
                    // Two stems of one voice in one column, with notes of one length, sound together: one chord (the
                    // lower octave «ad libitum», printed in brackets under the bass note on a stem of its own)
                    foreach (var s in bar.Staves)
                        foreach (var together in s.Where(c => !c.IsRest && c.Heads.All(h => h.Stem != null)).GroupBy(c => (c.Voice, c.Column)).Where(g => g.Count() > 1).ToList())
                        {
                            var chord = together.First();
                            if (together.Any(c => Math.Abs(c.Read - chord.Read) > 0.01)) continue;
                            foreach (var other in together.Skip(1)) { chord.Heads.AddRange(other.Heads); s.Remove(other); }
                        }
                    // A triplet: the three notes of a voice of its staff, alike in length, whose middle stands under
                    // (or over) the figure 3 - and every voice of the bar that moves with them through the same three
                    // columns. Each lasts two thirds of what is printed. A duplet is two notes under a figure 2, each
                    // half as long again as printed (two in the time of three); a figure 4 stands with four notes
                    foreach (var (tx, _, tn, count) in system.Tuplets.Where(t => t.X > bar.Left && t.X < bar.Right))
                    {
                        var three = UnderFigure(bar.Staves[tn], tx, count, inter);
                        if (three == null) continue;
                        int of = count == 3 ? 2 : 3;
                        if (count == 4)
                        {
                            // Four notes take the time of three of them, or of six (four eighths over two dotted
                            // beats): the page says which only by what else the bar holds. With the right one the line
                            // of the staff is as long as a voice of the staff nearest to it
                            double printed = bar.Staves[tn].Sum(c => c.Read), value = three[0].Read;
                            int near = Enumerable.Range(0, bar.Staves.Length).Where(k => k != tn).OrderBy(k => Math.Abs(k - tn))
                                .SelectMany(k => bar.Staves[k].GroupBy(c => c.Voice).Select(v => v.Sum(c => c.Read)))
                                .Select(sum => new[] { 3, 6 }.FirstOrDefault(n => Math.Abs(printed + (n - 4) * value - sum) < 0.01)).FirstOrDefault(n => n > 0);
                            if (near > 0) of = near;
                        }
                        MakeTuplet(bar, bar.Staves[tn], three, count, of);
                    }
                    foreach (var (tx, _, tn, _) in system.BareThrees.Where(t => t.X > bar.Left && t.X < bar.Right)) bareThrees.Add((bar, bar.Staves[tn], tx));
                    // A whole note has no stem to say its voice: printed in the column of a stemmed chord of the upper
                    // voice it is the other voice, held under it
                    foreach (var s in bar.Staves)
                        foreach (var whole in s.Where(c => !c.IsRest && c.Voice == 1 && c.Heads.All(h => h.Stem == null)).ToList())
                            if (s.Any(c => c != whole && !c.IsRest && c.Voice == 1 && c.Column == whole.Column && c.Heads.Any(h => h.Stem != null))
                                && !s.Any(c => c.Voice == 2 && c.Column == whole.Column))
                                whole.Voice = 2;
                    // With both voices on stems in its column, a stemless hollow head a third or less from a hollow
                    // head of one of them is one more note of that chord: its stem was read only as far as the first
                    // head (the other voice's stem runs on beside it and hides where it ends)
                    foreach (var s in bar.Staves)
                        foreach (var whole in s.Where(c => !c.IsRest && c.Heads.All(h => h.Stem == null && h.Void)).ToList())
                        {
                            var beside = s.Where(c => c != whole && !c.IsRest && c.Column == whole.Column && c.Heads.All(h => h.Stem != null)).ToList();
                            if (!beside.Any(c => c.Voice == 1) || !beside.Any(c => c.Voice == 2)) continue;
                            int Apart(Chord c) => c.Heads.Where(h => h.Void).Select(h => whole.Heads.Min(w => Math.Abs(w.Step - h.Step))).DefaultIfEmpty(99).Min();
                            var chord = beside.MinBy(Apart)!;
                            // (or beyond them all: the octave under the bass, at the far end of its stem)
                            var steps = beside.SelectMany(c => c.Heads).Select(h => h.Step).ToList();
                            if (Apart(chord) > 2 && !whole.Heads.All(w => w.Step < steps.Min()) && !whole.Heads.All(w => w.Step > steps.Max())) continue;
                            chord.Heads.AddRange(whole.Heads);
                            s.Remove(whole);
                        }
                    // Stems up and down are two voices only where they sound together: a single line turns its stems
                    // with the height of its notes and is one voice
                    foreach (var s in bar.Staves)
                    {
                        // (a rest printed once and given to both voices does not make them sound together: as one
                        // voice it is one rest)
                        bool Shared(Chord r) => r.IsRest && s.Any(o => o != r && o.IsRest && o.Voice != r.Voice && o.X == r.X);
                        if (!s.Any(a => !Shared(a) && s.Any(b => !Shared(b) && a.Voice != b.Voice && a.Column == b.Column)))
                        {
                            s.RemoveAll(r => r.IsRest && r.Voice == 2 && s.Any(o => o.IsRest && o.Voice == 1 && o.X == r.X));
                            foreach (var chord in s) { chord.Stemmed = chord.Voice; chord.Voice = 1; }
                        }
                    }
                    // A system with fewer staves than the piece (the organ alone before the voice comes in): its staves
                    // are the parts whose clefs they show
                    int[] map = piece.StavesOf(system);
                    if (map.Where((p, n) => p != n).Any())
                    {
                        int width = map.Max() + 1;
                        var laid = Enumerable.Range(0, width).Select(_ => new List<Chord>()).ToArray();
                        var clefs = Enumerable.Repeat('\0', width).ToArray();
                        for (int n = 0; n < map.Length; n++) (laid[map[n]], clefs[map[n]]) = (bar.Staves[n], bar.Clefs[n]);
                        (bar.Staves, bar.Clefs) = (laid, clefs);
                    }
                    bar.Fifths = piece.KeysOf(system, map, keyVotes);
                    piece.Bars.Add(bar);
                    systemOf[bar] = system;
                }
            }
        // A tie over the end of a system: the last note of a voice has an arc that leaves it towards the margin, and the
        // first note of that staff in the next system is the same note
        for (int m = 0; m + 1 < piece.Bars.Count; m++)
        {
            Bar bar = piece.Bars[m], next = piece.Bars[m + 1];
            if (systemOf[bar] == systemOf[next] || bar.Staves.Length != next.Staves.Length) continue;
            for (int n = 0; n < bar.Staves.Length; n++)
                foreach (var voice in bar.Staves[n].Where(c => !c.IsRest).GroupBy(c => c.Voice))
                {
                    var lastChord = voice.MaxBy(c => c.X)!;
                    var firstChord = next.Staves[n].Where(c => !c.IsRest && c.Voice == voice.Key).MinBy(c => c.X)
                        ?? next.Staves[n].Where(c => !c.IsRest).MinBy(c => c.X);
                    if (firstChord == null || next.Staves[n].Any(c => c.IsRest && c.X < firstChord.X)) continue;
                    double inter = bar.Interline;
                    foreach (var head in lastChord.Heads.Where(h => !h.Tied && firstChord.Heads.Any(o => o.Step == h.Step && o.Accidental == null)))
                        if (systemOf[bar].Arcs.Any(a => a.Left > head.X && a.Left < head.X + 3 * inter && (a.Right > head.X + 3.2 * inter || a.Right > bar.Right - inter)
                                && Math.Abs(a.Y - head.Y) < 2.6 * inter && !bar.Staves[n].Any(c => c.Voice == voice.Key && c.X > head.X + inter && c.X < a.Right)))
                            head.Tied = true;
                }
        }
        piece.BarLength = piece.Bars.SelectMany(b => b.Staves.SelectMany(s => s.GroupBy(c => c.Voice).Select(v => v.Where(c => !c.Block).Sum(c => c.Read))))
            .Where(sum => sum >= 1).GroupBy(sum => Math.Round(sum * 4) / 4).OrderByDescending(g => g.Count()).ThenBy(g => g.Key)
            .Select(g => g.Key).FirstOrDefault(4);
        // A hanging block beside notes is a rest of four quarters only where the bar has room for it after them;
        // elsewhere it is the whole-bar rest of the other voice, as before
        foreach (var bar in piece.Bars)
        {
            bool gone = false;
            foreach (var s in bar.Staves)
                gone |= s.RemoveAll(r => r.Block && (piece.BarLength < 5.99 || s.Where(c => c.Voice == r.Voice).Sum(c => c.Read) > piece.BarLength + 0.01)) > 0;
            if (gone) Renumber(bar);
        }
        // (the columns left empty by what was taken out of a bar are closed up)
        static void Renumber(Bar bar)
        {
            var left = bar.Staves.SelectMany(s => s).Select(c => c.Column).Distinct().OrderBy(c => c).ToList();
            foreach (var chord in bar.Staves.SelectMany(s => s)) chord.Column = left.IndexOf(chord.Column);
        }
        // A rest that is all its staff holds in the bar, as long as the bar: it is printed in the middle of the bar and
        // begins with it, whatever stands above or below it there (as long as the piece's bars, or as every voice of
        // the other staves: where the metre changes for a bar or two the silent staves show the new length so)
        foreach (var bar in piece.Bars.Where(b => !b.Free))
        {
            var others = bar.Staves.Where(s => s.Count != 1 || !s[0].IsRest).SelectMany(s => s).ToList();
            var sums = bar.Staves.Where(s => s.Count != 1 || !s[0].IsRest).SelectMany(s => s.GroupBy(c => c.Voice).Select(v => v.Sum(c => c.Read))).ToList();
            var alone = bar.Staves.Where(s => s.Count == 1 && s[0].IsRest && (Math.Abs(s[0].Read - piece.BarLength) < 0.01 || sums.All(sum => Math.Abs(sum - s[0].Read) < 0.01))).Select(s => s[0]).ToList();
            if (alone.Count == 0 || others.Count == 0) continue;
            foreach (var rest in alone) rest.Column = others.Min(c => c.Column);
            Renumber(bar);
        }
        // A rest as long as the whole bar beside notes and rests that fill the bar by themselves is the silence of the
        // other voice (a half rest printed for a whole bar of 2/4, the upper voice's rests pushed out of the staff):
        // it begins with the bar too
        foreach (var bar in piece.Bars.Where(b => !b.Free))
        {
            bool moved = false;
            foreach (var s in bar.Staves)
                foreach (var r in s.Where(c => c.IsRest && !c.Block && Math.Abs(c.Read - piece.BarLength) < 0.01).ToList())
                    if (s.Count > 1 && s.All(c => c.Voice == r.Voice) && Math.Abs(s.Where(c => c != r).Sum(c => c.Read) - piece.BarLength) < 0.01)
                    {
                        r.Voice = 3 - r.Voice;
                        r.Column = bar.Staves.SelectMany(o => o).Min(c => c.Column);
                        moved = true;
                    }
            if (moved) Renumber(bar);
        }
        // A whole note does not fit a bar of three quarters or less: there a stemless hollow head is a pocket of ink
        // (under a tie, beside a dot), not a note
        if (piece.BarLength < 3.99)
            foreach (var bar in piece.Bars.Where(b => !b.Free))
            {
                // (a bar of nothing but such notes is a recitation, «ben declamato»: breves and whole notes on which a
                // line of words is said - they stay)
                if (!bar.Staves.Any(s => s.Any(c => !c.IsRest && c.Heads.Any(h => h.Stem != null)))) continue;
                foreach (var s in bar.Staves)
                    s.RemoveAll(c => !c.IsRest && c.Heads.All(h => h.Void && h.Stem == null) && s.Any(o => o != c && !o.IsRest));
                Renumber(bar);
            }
        // A stemless note as long as the whole bar shares its voice with nothing: beside the rests and notes of a
        // voice it is the other one, held under them
        foreach (var s in piece.Bars.Where(b => !b.Free).SelectMany(b => b.Staves))
            if (s.Count > 1 && s.All(c => c.Voice == 1) && s.Count(c => !c.IsRest && c.Heads.All(h => h.Stem == null) && c.Read >= piece.BarLength - 0.01) == 1
                && (Math.Abs(s.Sum(c => c.Read) - 2 * piece.BarLength) < 0.26
                    // (or beside a voice that comes in late with no rest, from the other staff of a keyboard: two notes
                    // or more on stems, half a bar at least)
                    || (s.Count > 2 && s.Sum(c => c.Read) >= 1.5 * piece.BarLength - 0.01 && s.Sum(c => c.Read) < 2 * piece.BarLength
                        && s.Count(c => !c.IsRest && c.Heads.All(h => h.Stem != null)) == s.Count - 1 && AsLongAsItsNote(s)
                        // (not where the note fits the room the others leave as a half note whose stem was not seen)
                        && Math.Abs(2 * piece.BarLength - s.Sum(c => c.Read) - piece.BarLength / 2) > 0.01)))
            {
                foreach (var chord in s) chord.Stemmed = 0;
                s.First(c => !c.IsRest && c.Heads.All(h => h.Stem == null) && c.Read >= piece.BarLength - 0.01).Voice = 2;
            }
        // (the bar is as long as that note by what the other staves hold: none has a voice as long as this whole line)
        bool AsLongAsItsNote(List<Chord> s) => piece.Bars.First(b => b.Staves.Contains(s)).Staves.Where(o => o != s).SelectMany(o => o.GroupBy(c => c.Voice).Select(v => v.Sum(c => c.Read))).ToList() is var sums
            && sums.Any(sum => Math.Abs(sum - piece.BarLength) < 0.01) && !sums.Any(sum => sum > piece.BarLength + 0.01);
        // The rests of a staff that fill the bar by themselves, beside notes that fill it too, are the silence of the
        // other voice (the bass rests a bar under the tenor's notes): a rest was given to the only voice with notes
        foreach (var s in piece.Bars.Where(b => !b.Free).SelectMany(b => b.Staves))
            // (so is the one half rest over a whole note: a block that sits on its line is printed for the one that
            // hangs now and then, and a whole note leaves it no room)
            if (s.All(c => c.Voice == 1) && s.Any(c => c.IsRest) && s.Any(c => !c.IsRest)
                && (Math.Abs(s.Where(c => c.IsRest).Sum(c => c.Read) - piece.BarLength) < 0.01
                    || (s.Count(c => c.IsRest) == 1 && s.Count == 2 && s.Any(c => c.IsRest && c.Read == 2) && s.Any(c => !c.IsRest && c.Heads.All(h => h.Void && h.Stem == null))))
                && Math.Abs(s.Where(c => !c.IsRest).Sum(c => c.Read) - piece.BarLength) < 0.01)
            {
                // (one rest for the whole bar is printed in its middle and begins with the bar)
                var rests = s.Where(c => c.IsRest).ToList();
                if (rests.Count == 1) rests[0].Column = s.Where(c => !c.IsRest).Min(c => c.Column);
                foreach (var rest in rests) rest.Voice = 2;
            }
        // Two voices that never begin together (a held note above, moving notes below it) are still two: as one line
        // they would overfill the bar
        // (unless a voice of another staff is just as long: then the bar itself is longer - the organ in 9/8 under a
        // choir in 3/4 - and the line fills it)
        foreach (var bar in piece.Bars)
            foreach (var s in bar.Staves)
                // (nor does it overfill a free bar that another staff shows to be longer than the piece's own: a bass
                // line whose stems turn is one line while it is no longer than the longest voice printed over it)
                if (s.Any(c => c.Stemmed == 2) && s.Any(c => c.Stemmed == 1)
                    && s.Sum(c => c.Read) > Math.Max(piece.BarLength, bar.Staves.Where(o => o != s).SelectMany(o => o.GroupBy(c => c.Voice)).Select(v => v.Sum(c => c.Read)).DefaultIfEmpty(0).Max()) + 0.24
                    // (a melody alone with no metre printed: a bar is as long as its notes say, and the line is two
                    // voices only if both come to the same length)
                    && (piece.Metered || bar.Staves.Length > 1 || Math.Abs(s.Where(c => c.Stemmed == 1).Sum(c => c.Read) - s.Where(c => c.Stemmed == 2).Sum(c => c.Read)) < 0.01)
                    && !bar.Staves.Any(o => o != s && o.GroupBy(c => c.Voice).Any(v => Math.Abs(v.Sum(c => c.Read) - s.Sum(c => c.Read)) < 0.01)))
                    foreach (var chord in s) chord.Voice = chord.Stemmed;
        // A free bar, longer than the piece's own: the line a staff holds before its two voices first sound together
        // goes on in one of them, the voice of its first note, whichever way its stems turn (the bass that parts in two
        // only at the end of the bar, p193 b18)
        foreach (var bar in piece.Bars)
            foreach (var s in bar.Staves)
            {
                // (a rest printed once and given to both voices does not make them sound together)
                bool Shared(Chord r) => r.IsRest && s.Any(o => o != r && o.IsRest && o.Voice != r.Voice && o.X == r.X);
                int together = s.Where(a => !Shared(a) && s.Any(b => !Shared(b) && a.Voice != b.Voice && a.Column == b.Column)).Select(c => c.Column).DefaultIfEmpty(-1).Min();
                var line = s.Where(c => c.Column < together).ToList();
                if (line.Where(c => !c.IsRest).Select(c => c.Voice).Distinct().Count() < 2) continue;
                int voice = line.First(c => !c.IsRest).Voice;
                // (where every voice of the other staves is longer than the piece's bar - one note misread makes one
                // voice so, not all - and that voice then fills the bar just as the longest of them, and failed to before)
                var sums = bar.Staves.Where(o => o != s).SelectMany(o => o.GroupBy(c => c.Voice)).Select(v => v.Sum(c => c.Read)).ToList();
                double full = sums.DefaultIfEmpty(0).Max();
                if (sums.Count == 0 || sums.Any(sum => sum < piece.BarLength + 0.24)) continue;
                var twins = line.Where(r => Shared(r) && r.Voice != voice).ToList();
                double Sum(int v) => s.Where(c => !twins.Contains(c) && (line.Contains(c) ? voice : c.Voice) == v).Sum(c => c.Read);
                if (Math.Abs(Sum(voice) - full) > 0.01 || Sum(3 - voice) > full + 0.01 || Math.Abs(s.Where(c => c.Voice == voice).Sum(c => c.Read) - full) < 0.01) continue;
                foreach (var twin in twins) { s.Remove(twin); line.Remove(twin); }
                foreach (var chord in line) chord.Voice = voice;
            }
        // A figure 3 with no bracket and no beam beside it (a slanted bracket, a slur: so are fingerings printed) is a
        // triplet where the music says so: three notes alike stand under it, and their voice is longer than the bar
        // by just what the triplet takes away
        foreach (var (bar, staff, tx) in bareThrees.Where(f => !f.Bar.Free))
        {
            if (UnderFigure(staff, tx, 3, bar.Interline) is not { } three) continue;
            double over = staff.Where(c => c.Voice == three[0].Voice).Sum(c => c.Read) - piece.BarLength, times = over / three[0].Read;
            if (times > 0.99 && times < 2.01 && Math.Abs(times - Math.Round(times)) < 0.02) MakeTuplet(bar, staff, three, 3, 2);
        }
        // After a triplet the figure is often left out («simile»), or printed too poorly to be read: the three notes
        // right after a triplet, of the same value, are one too while their voice is too long by what it takes away
        foreach (var bar in piece.Bars.Where(b => !b.Free))
            foreach (var staff in bar.Staves)
                foreach (var voice in staff.GroupBy(c => c.Voice).Select(v => v.OrderBy(c => c.X).ToList()).ToList())
                    for (int i = voice.FindLastIndex(c => c.Tuplet == 3 && c.TupletOf == 2) + 1; i > 0 && i + 3 <= voice.Count; i += 3)
                    {
                        double value = voice[i - 1].Read * 1.5, times = (voice.Sum(c => c.Read) - piece.BarLength) / value;
                        var next = voice.GetRange(i, 3);
                        if (times < 0.99 || Math.Abs(times - Math.Round(times)) > 0.02 || next.Any(c => c.IsRest || c.Tuplet > 0 || Math.Abs(c.Read - value) > 0.01)) break;
                        MakeTuplet(bar, staff, next, 3, 2);
                        if (next[0].Tuplet == 0) break;
                    }
        // So are the three notes right BEFORE a triplet (their figure printed in pieces, or too poorly to be read), on
        // the same terms: alike, as long as its notes are printed, their voice too long by what a triplet takes away
        foreach (var bar in piece.Bars.Where(b => !b.Free))
            foreach (var staff in bar.Staves)
                foreach (var voice in staff.GroupBy(c => c.Voice).Select(v => v.OrderBy(c => c.X).ToList()).ToList())
                    for (int i = voice.FindIndex(c => c.Tuplet == 3 && c.TupletOf == 2) - 3; i >= 0; i -= 3)
                    {
                        double value = voice[i + 3].Read * 1.5, times = (voice.Sum(c => c.Read) - piece.BarLength) / value;
                        var before = voice.GetRange(i, 3);
                        if (times < 0.99 || Math.Abs(times - Math.Round(times)) > 0.02 || before.Any(c => c.IsRest || c.Tuplet > 0 || Math.Abs(c.Read - value) > 0.01)) break;
                        MakeTuplet(bar, staff, before, 3, 2);
                        if (before[0].Tuplet == 0) break;
                    }
        foreach (var bar in piece.Bars.Where(b => !b.Free))
        {
            SwapDots(bar, piece.BarLength);
            ThirdVoices(bar, piece.BarLength);
            TripletColumns(bar);
            Renumber(bar);
        }
        // A piece that shows two metres at once in two bars or more is written so: its other bars are believed on
        // less evidence
        piece._twoMetres = piece.Bars.Count(b => !b.Free && Polymetre(b, VoicesOf(b), sure: true, apply: false)) >= 2;
        for (int i = 0; i < piece.Bars.Count; i++) piece.Settle(piece.Bars[i], first: i == 0, last: i == piece.Bars.Count - 1);
        piece.RunOn(systemOf);
        foreach (var bar in piece.Bars.Where(b => !b.Free)) ShareStems(bar);
        return piece;
    }

    /// <summary>
    /// A free phrase may run past the end of its system: no bar line closes the system, and the last notes of the
    /// lower voices are held over into the next one, whose first bar has those voices coming in late by just as much
    /// (p183 b3, p192 b13). The last bar of such a system, where it does not add up by itself, and the first bar of the
    /// next one are one bar - kept so only where the two together add up.
    /// </summary>
    private void RunOn(Dictionary<Bar, SystemReading> systemOf)
    {
        for (int m = 0; m + 1 < Bars.Count; m++)
        {
            Bar bar = Bars[m], next = Bars[m + 1];
            // (the bar ends at the edge of its staff, not at a bar line: none was read at its right end. Lengths already
            // stretched for two metres at once would be stretched again)
            if (systemOf[bar] == systemOf[next] || bar.Page != next.Page || bar.Free || next.Free || systemOf[bar].Bars.Contains(bar.Right)
                || bar.Staves.Length != next.Staves.Length || !bar.Clefs.SequenceEqual(next.Clefs) || !bar.Fifths.SequenceEqual(next.Fifths)
                || bar.Repairs.Concat(next.Repairs).Any(r => r.StartsWith("due tempi", StringComparison.Ordinal)) || !bar.IsOdd) continue;
            double shift = bar.Right - next.Left;
            int columns = bar.Staves.SelectMany(s => s).Select(c => c.Column).DefaultIfEmpty(-1).Max() + 1;
            Chord Copy(Chord c, bool later) => new()
            {
                X = later ? c.X + shift : c.X, Voice = c.Voice, Stemmed = c.Stemmed, Heads = c.Heads, Read = c.Read, Quarters = c.Read,
                Column = later ? c.Column + columns : c.Column, Tuplet = c.Tuplet, TupletOf = c.TupletOf, Block = c.Block,
            };
            var both = new Bar
            {
                Staves = [.. bar.Staves.Select((s, n) => s.Select(c => Copy(c, false)).Concat(next.Staves[n].Select(c => Copy(c, true))).ToList())],
                Clefs = bar.Clefs, Fifths = bar.Fifths, Page = bar.Page, System = bar.System, Interline = bar.Interline,
                Left = bar.Left, Right = next.Right + shift, RepeatStart = bar.RepeatStart, RepeatEnd = next.RepeatEnd,
                EndingStart = bar.EndingStart, EndingStop = next.EndingStop,
            };
            Settle(both, first: m == 0, last: m + 2 == Bars.Count);
            if (both.IsOdd) continue;
            Bars[m] = both;
            Bars.RemoveAt(m + 1);
            systemOf[both] = systemOf[bar];
        }
    }

    /// <summary>
    /// Three voices on a staff: two of them have their stems the same way, so a long note and the first note of a
    /// moving line stand side by side (the short one pushed aside, nearer than what follows a long note ever is) or
    /// one over the other, and read as one voice they overfill it by just the long note. The long note sounds with
    /// the note of the same length the other voice has in its column, as one chord; with none there it is a voice of
    /// its own when it is as long as each of the other two. Either way the voices of the staff come to one length.
    /// </summary>
    private static void ThirdVoices(Bar bar, double full)
    {
        double inter = bar.Interline;
        foreach (var staff in bar.Staves)
            foreach (int v in new[] { 1, 2 })
            {
                var mine = staff.Where(c => c.Voice == v).ToList();
                var theirs = staff.Where(c => c.Voice == 3 - v).ToList();
                // Alone on its staff, a note on a stem as long as the whole bar that begins it, and well after it a line
                // on stems the same way that is shorter than the bar, all on its far side (under the line with stems
                // up): the line is an inner voice come over from the other staff of a keyboard with no rest, the long
                // note (the pedal held under the tenor) is the other voice, p126 b21. (Not in a bar the other staves
                // show to be longer than that note: there the line goes on after it, p019 b13)
                if (theirs.Count == 0 && mine.Count >= 2 && mine.MinBy(c => c.X) is { IsRest: false } longNote
                    && longNote.Heads.All(h => h.Stem != null) && Math.Abs(longNote.Read - full) < 0.01
                    && !bar.Staves.Where(o => o != staff).SelectMany(o => o.GroupBy(c => c.Voice)).Any(o => o.Sum(c => c.Read) > full + 0.01)
                    && mine.Where(c => c != longNote).ToList() is var line && line.All(c => !c.IsRest)
                    && line.Min(c => c.X) - longNote.X > 2.6 * inter && line.Sum(c => c.Read) < full - 0.01
                    && (v == 1 ? longNote.Heads.Max(h => h.Step) < line.SelectMany(c => c.Heads).Min(h => h.Step)
                        : longNote.Heads.Min(h => h.Step) > line.SelectMany(c => c.Heads).Max(h => h.Step)))
                {
                    longNote.Voice = 3 - v;
                    continue;
                }
                if (mine.Count < 2 || theirs.Count == 0 || staff.Any(c => c.Voice > 2) || mine.Sum(c => c.Read) < full + 0.01) continue;
                foreach (var held in mine.Where(c => !c.IsRest && c.Heads.All(h => h.Stem != null)))
                {
                    var next = mine.Where(c => c != held && !c.IsRest).MinBy(c => Math.Abs(c.X - held.X));
                    if (next == null) continue;
                    // (the moving line may begin with a rest, given to the other voice: printed right after the long
                    // note, before the line's first note)
                    var rest = theirs.FirstOrDefault(c => c.IsRest && !c.Block && c.X > held.X + 0.5 * inter && c.X - held.X < 2.6 * inter
                        && !mine.Any(o => o.IsRest && o.X == c.X) && !mine.Any(o => o != held && o.X > held.X && o.X < c.X));
                    var first = rest ?? next;
                    if (Math.Abs(first.X - held.X) > 2.6 * inter || first.Read > held.Read - 0.01) continue;
                    double mySum = mine.Sum(c => c.Read) - held.Read + (rest?.Read ?? 0), theirSum = theirs.Sum(c => c.Read) - (rest?.Read ?? 0);
                    if (Math.Abs(mySum - theirSum) > 0.01) continue;
                    var with = theirs.FirstOrDefault(c => !c.IsRest && Math.Abs(c.X - held.X) < 0.9 * inter && Math.Abs(c.Read - held.Read) < 0.01 && c.Heads.All(h => h.Stem != null));
                    int column = held.Column;
                    if (with != null)
                    {
                        with.Heads.AddRange(held.Heads);
                        with.Heads.Sort((a, b) => b.Step.CompareTo(a.Step));
                        staff.Remove(held);
                        // (the short note pushed to the left began a column of its own, just before the one of the
                        // long notes: what the other staves print there begins with them too)
                        column = with.Column;
                        var moved = bar.Staves.SelectMany(s => s.Where(c => c.Column == held.Column).Select(c => (Staff: s, Chord: c))).ToList();
                        if (held.Column != column && !moved.Any(m => m.Staff.Any(c => c.Column == column && c.Voice == m.Chord.Voice)))
                            foreach (var m in moved) m.Chord.Column = column;
                    }
                    else if (Math.Abs(held.Read - mySum) < 0.01 && held.Column <= staff.Min(c => c.Column)) held.Voice = 3;
                    else if (rest == null && EntersLate(mine, held, next, mySum))
                    {
                        // A third voice that comes in after the bar has begun, with no rest before it, and holds its
                        // note to the end of the bar beside the moving line (p221 b7 b9): it begins with the note of
                        // the line it is printed against
                        held.Voice = 3;
                        held.Column = next.Column;
                        break;
                    }
                    else continue;
                    if (rest != null) rest.Voice = v;
                    first.Column = column;
                    break;
                }
            }
    }

    /// <summary>
    /// The long note <paramref name="held"/> read into a voice, beside that voice's note <paramref name="next"/>, lasts
    /// just from there to the end of the bar: what the voice sings before the two, plus the long note, is the whole voice.
    /// </summary>
    private static bool EntersLate(List<Chord> mine, Chord held, Chord next, double mySum)
    {
        double before = mine.Where(c => c != held && c.X < Math.Min(held.X, next.X)).Sum(c => c.Read);
        return before > 0.01 && Math.Abs(before + held.Read - mySum) < 0.01;
    }

    /// <summary>
    /// One dot for two heads: where the notes of two voices stand a second or a third apart, side by side, the dot of
    /// one is printed in the space the other would have its own in. It was given to the wrong one of the two when the dotted
    /// voice is too long for the bar by just the dot and the other too short by it: then it is the other's.
    /// </summary>
    private static void SwapDots(Bar bar, double full)
    {
        foreach (var staff in bar.Staves)
            foreach (var dotted in staff.Where(c => !c.IsRest && c.Tuplet == 0 && c.Heads.All(h => h.Dots == 1 && h.Stem != null)).ToList())
            {
                var plain = staff.FirstOrDefault(c => !c.IsRest && c.Voice != dotted.Voice && Math.Abs(c.X - dotted.X) < 1.8 * bar.Interline && c.Tuplet == 0 && c.Heads.All(h => h.Dots == 0 && h.Stem != null)
                    && Math.Abs(dotted.Read - 1.5 * c.Read) < 0.01 && c.Heads.Any(a => dotted.Heads.Any(b => Math.Abs(a.Step - b.Step) is 1 or 2)));
                if (plain == null || (plain.Column != dotted.Column && staff.Any(c => c != plain && c.Voice == plain.Voice && c.Column == dotted.Column))) continue;
                double dot = dotted.Read / 3;
                double mine = staff.Where(c => c.Voice == dotted.Voice).Sum(c => c.Read);
                if (Math.Abs(mine - dot - full) > 0.01 || Math.Abs(mine - staff.Where(c => c.Voice == plain.Voice).Sum(c => c.Read) - 2 * dot) > 0.01) continue;
                foreach (var head in dotted.Heads) head.Dots = 0;
                foreach (var head in plain.Heads) head.Dots = 1;
                dotted.Read = dotted.Quarters = dotted.Read - dot;
                plain.Read = plain.Quarters = plain.Read + dot;
                plain.Column = dotted.Column;
                bar.Repairs.Add("punto all'altra voce");
            }
    }

    /// <summary>
    /// Two voices on one stem: where the voices of a staff move together the engraver gives their notes one stem (and
    /// a chord of whole notes has none to tell them apart). A voice that falls silent with no rest, while the other
    /// voice sounds chords of two notes or more that fill that silence exactly, sings the note of those chords on its
    /// own side: the lowest for the lower voice, the highest for the upper one.
    /// </summary>
    private static void ShareStems(Bar bar)
    {
        foreach (var staff in bar.Staves)
            foreach (int voice in new[] { 1, 2 })
            {
                var own = staff.Where(c => c.Voice == voice).OrderBy(c => c.Onset).ToList();
                var other = staff.Where(c => c.Voice == 3 - voice && !c.IsRest).OrderBy(c => c.Onset).ToList();
                if (own.Count == 0 || other.Count == 0) continue;
                for (int i = 0; i < own.Count; i++)
                {
                    double from = own[i].Onset + own[i].Quarters, to = i + 1 < own.Count ? own[i + 1].Onset : bar.Length;
                    if (to - from < 0.24) continue;
                    var over = other.Where(c => c.Onset > from - 0.01 && c.Onset + c.Quarters < to + 0.01).ToList();
                    // One head on one stem for both voices: a voice that walks by step into the note of the other (or
                    // stays on it) between two notes of its own, silent just as long as that one note lasts, sings it too
                    if (over.Count == 1 && over[0].Heads.Count == 1 && Math.Abs(over[0].Onset - from) < 0.01 && Math.Abs(over[0].Quarters - (to - from)) < 0.01
                        && !own[i].IsRest && i + 1 < own.Count && !own[i + 1].IsRest && over[0].Heads[0].Stem != null
                        && own[i].Heads.Any(h => h.Clef == over[0].Heads[0].Clef && Math.Abs(h.Step - over[0].Heads[0].Step) <= 1))
                    {
                        staff.Add(new Chord
                        {
                            X = over[0].X, Voice = voice, Stemmed = over[0].Stemmed, Heads = [over[0].Heads[0]], Read = over[0].Read, Quarters = over[0].Quarters,
                            Onset = over[0].Onset, Column = over[0].Column, Tuplet = over[0].Tuplet, TupletOf = over[0].TupletOf,
                        });
                        bar.Repairs.Add("una testa per due voci");
                        // (only where that makes the bar whole: in a bar that still does not add up it is one more guess)
                        if (bar.IsOdd)
                        {
                            staff.RemoveAt(staff.Count - 1);
                            bar.Repairs.RemoveAt(bar.Repairs.Count - 1);
                        }
                        continue;
                    }
                    if (over.Count == 0 || over.Any(c => c.Heads.Count < 2) || Math.Abs(over[0].Onset - from) > 0.01
                        || Math.Abs(over.Sum(c => c.Quarters) - (to - from)) > 0.01) continue;
                    foreach (var chord in over)
                    {
                        var head = voice == 2 ? chord.Heads.MinBy(h => h.Step)! : chord.Heads.MaxBy(h => h.Step)!;
                        chord.Heads.Remove(head);
                        staff.Add(new Chord
                        {
                            X = chord.X, Voice = voice, Stemmed = chord.Stemmed, Heads = [head], Read = chord.Read, Quarters = chord.Quarters,
                            Onset = chord.Onset, Column = chord.Column, Tuplet = chord.Tuplet, TupletOf = chord.TupletOf,
                        });
                    }
                }
            }
    }

    /// <summary>
    /// The notes a tuplet's figure printed at <paramref name="tx"/> stands with: as many notes of one voice of its
    /// staff as the figure says, alike in length, whose middle is under (or over) the figure. Null when there are none.
    /// </summary>
    private static List<Chord>? UnderFigure(List<Chord> staff, double tx, int count, int inter)
    {
        var notes = staff.Where(c => !c.IsRest).GroupBy(c => c.Voice).Select(v => v.OrderBy(c => c.X).ToList())
            .SelectMany(v => Enumerable.Range(0, Math.Max(0, v.Count - count + 1)).Select(i => v.GetRange(i, count)))
            .Where(t => !t.Any(c => c.Tuplet > 0) && t.All(c => Math.Abs(c.Read - t[0].Read) < 0.01) && t[0].Read <= 2)
            .OrderBy(t => Math.Abs((t[0].X + t[^1].X) / 2 - tx)).FirstOrDefault();
        return notes == null || Math.Abs((notes[0].X + notes[^1].X) / 2 - tx) > 1.5 * inter ? null : notes;
    }

    /// <summary>
    /// Makes a tuplet of <paramref name="notes"/> and of every voice of the bar that moves with them through the same
    /// columns: <paramref name="count"/> notes in the time of <paramref name="of"/>.
    /// </summary>
    private static void MakeTuplet(Bar bar, List<Chord> staff, List<Chord> notes, int count, int of)
    {
        var columns = notes.Select(c => c.Column).ToList();
        double value = notes[0].Read;
        // (a 2 or a 4 is printed on every staff it holds for: over a choir in another metre the same
        // columns are plain notes)
        foreach (var voice in bar.Staves.Where(st => count == 3 || st == staff).SelectMany(st => st.Where(c => !c.IsRest).GroupBy(c => c.Voice)))
        {
            var with = voice.Where(c => columns.Contains(c.Column) && c.Tuplet == 0 && Math.Abs(c.Read - value) < 0.01).ToList();
            if (with.Count != count) continue;
            foreach (var chord in with) { chord.Tuplet = count; chord.TupletOf = of; chord.Read = chord.Quarters = chord.Read * of / count; }
        }
    }

    /// <summary>
    /// Ties: two notes of the same pitch, one after the other on stems of the same direction, with an arc from one to
    /// the other at their height. (An arc between different pitches is a slur and changes no length.)
    /// </summary>
    private static void Ties(SystemReading system, List<Bar> bars, int inter)
    {
        for (int n = 0; n < system.Staves.Count; n++)
            foreach (var line in bars.SelectMany(b => b.Staves[n]).Where(c => !c.IsRest).GroupBy(c => c.Voice))
            {
                var chords = line.OrderBy(c => c.X).ToList();
                for (int i = 0; i + 1 < chords.Count; i++)
                    foreach (var head in chords[i].Heads)
                    {
                        var next = chords[i + 1].Heads.FirstOrDefault(h => h.Step == head.Step);
                        if (next == null || next.Accidental != null) continue;
                        // What the arcs cover of the way from one head to the other
                        double from = head.X + 0.9 * inter, to = next.X - 0.9 * inter;
                        if (to - from < 0.5 * inter) continue;
                        // (a long tie sags further from its notes than a short one)
                        double sag = 2.2 * inter + 0.03 * (to - from);
                        var spans = system.Arcs.Where(a => a.Right > from && a.Left < to && a.Left > head.X - 0.6 * inter && a.Right < next.X + 0.6 * inter
                                && Math.Abs(a.Y - (head.Y + next.Y) / 2) < sag)
                            .Select(a => (Left: Math.Max(a.Left, from), Right: Math.Min(a.Right, to))).OrderBy(s => s.Left).ToList();
                        double covered = 0, reach = from;
                        foreach (var (left, right) in spans)
                        {
                            if (right > Math.Max(left, reach)) covered += right - Math.Max(left, reach);
                            reach = Math.Max(reach, right);
                        }
                        if (covered >= 0.5 * (to - from)) head.Tied = true;
                    }
            }
    }

    /// <summary>Chords of any staff printed at the same place across the bar stand in one column.</summary>
    private static void Columns(Bar bar, int inter)
    {
        // Two voices of a staff a second apart (or on one note) cannot stand one above the other: one is printed just
        // to the right of the other (after its dot, when it has one) and still begins with it. Mostly the lower voice
        // is the one on the right; engravers put a unison either way
        var place = new Dictionary<Chord, double>();
        foreach (var staff in bar.Staves)
            foreach (var right in staff.Where(c => !c.IsRest))
            {
                // (a whole note has no stem to say its voice: beside a stemmed note on its own line or space it is the
                // other voice's, and its head is wider still)
                bool whole = right.Heads.All(h => h.Stem == null && h.Void);
                // (how far apart they may stand is measured on their own staff: its print may be larger than the page's)
                double wide = Math.Max(inter, right.Heads[0].Staff.Interline(right.X));
                var left = staff.Where(c => (c.Voice != right.Voice || (whole && c.Heads.All(h => h.Stem != null))) && !c.IsRest && right.X - c.X > (Crossed(c, right) ? 0.6 : 0.9) * inter
                        && right.X - c.X < (c.Heads.Any(h => h.Dots > 0) ? 2.6 : whole ? 2.25 : Wide(c, right) ? 2.1 : 1.8) * wide
                        // (two chords of long notes that are clusters of seconds themselves stand side by side whichever
                        // voice is on the right)
                        // (crossed voices far from each other's pitch stand head against head: 1.67 interlines apart
                        // they are one note after the other, an octave leap of a single line with its stems turned)
                        && (Crossed(c, right) && (c.Heads.Any(h => h.Dots > 0) || right.X - c.X < 1.5 * wide) || c.Heads.Any(a => right.Heads.Any(b => Math.Abs(a.Step - b.Step) <= (right.Voice == 2 || Cluster(c, right) ? 1 : 0)))
                            // (now and then the UPPER voice is the one pushed right of a second, close against the other)
                            || right.Voice == 1 && !whole && right.X - c.X < 1.5 * wide && c.Heads.Any(a => right.Heads.Any(b => b.Step - a.Step == 1))))
                    .OrderBy(c => right.X - c.X).FirstOrDefault();
                if (left != null && !staff.Any(c => c.Voice == right.Voice && c != right && c != left && Math.Abs(c.X - left.X) <= 0.9 * inter)) place[right] = left.X;
            }
        // What another staff prints right under or over a note pushed aside so (the rest of a silent voice, a note of
        // the pedal) begins with it too: nothing stands so near the column before it by itself
        foreach (var (right, x) in place.ToList())
            foreach (var other in bar.Staves.Where(s => !s.Contains(right)).SelectMany(s => s))
                if (!place.ContainsKey(other) && Math.Abs(other.X - right.X) < 0.5 * inter && !bar.Staves.SelectMany(s => s).Any(c => c != other && Math.Abs(c.X - x) <= 0.9 * inter
                    && bar.Staves.First(s => s.Contains(c)) == bar.Staves.First(s => s.Contains(other)) && c.Voice == other.Voice))
                    place[other] = x;
        // (hollow heads are wider, and two long notes are never printed so close one after the other)
        static bool Wide(Chord a, Chord b) => a.Heads.All(h => h.Void) && b.Heads.All(h => h.Void);
        static bool Cluster(Chord a, Chord b) => Wide(a, b) && a.Heads.Count > 1 && b.Heads.Count > 1;
        // (the voices cross: the note with its stem down is higher than the one with its stem up, the two stems would
        // run into each other's heads, so the notes are printed side by side)
        static bool Crossed(Chord a, Chord b) => a.Voice != b.Voice && a.Heads.All(h => h.Stem != null) && b.Heads.All(h => h.Stem != null)
            && (a.Voice == 2 ? a : b).Heads.Min(h => h.Step) > (a.Voice == 2 ? b : a).Heads.Max(h => h.Step);
        double X(Chord c) => place.GetValueOrDefault(c, c.X);
        var all = bar.Staves.SelectMany(s => s).OrderBy(X).ToList();
        int column = -1;
        double at = double.NegativeInfinity;
        foreach (var chord in all)
        {
            if (X(chord) - at > 0.9 * inter) { column++; at = X(chord); }
            chord.Column = column;
        }
        // A column is measured from its leftmost chord: one head pushed a little to the left (a second beside it, a
        // stem in the way) leaves the last chords of its own column just out of reach. Two columns whose middles are
        // closer than a head, with no voice in both, are one
        var staffOf = new Dictionary<Chord, int>();
        for (int n = 0; n < bar.Staves.Length; n++) foreach (var chord in bar.Staves[n]) staffOf[chord] = n;
        for (int c = 0; c < column; c++)
        {
            var here = all.Where(ch => ch.Column == c).ToList();
            var next = all.Where(ch => ch.Column == c + 1).ToList();
            if (next.Average(X) - here.Average(X) >= 0.9 * inter) continue;
            if (here.Any(a => next.Any(b => staffOf[a] == staffOf[b] && a.Voice == b.Voice))) continue;
            foreach (var chord in all.Where(ch => ch.Column > c)) chord.Column--;
            column--;
            c--;
        }
    }

    /// <summary>
    /// Two against three: the second and the third note of a triplet begin a third of the way through it, where no
    /// note or rest of a voice in plain time can begin. Printed almost over one another (closer than a head, p250 b4:
    /// the triplet's middle note and an eighth rest of the staff below) they still are two columns, in the order they
    /// are printed. Only where the two voices, as read, are as long as each other: a voice longer than the rest has a
    /// triplet that was not seen (a quarter and an eighth under the figure, p024 b9), and its notes do begin there.
    /// </summary>
    private static void TripletColumns(Bar bar)
    {
        var inner = new HashSet<Chord>();
        var length = new Dictionary<Chord, double>();
        foreach (var voice in bar.Staves.SelectMany(s => s.GroupBy(c => c.Voice)))
        {
            int k = 0;
            double sum = voice.Sum(c => c.Read);
            foreach (var chord in voice.OrderBy(c => c.X))
            {
                length[chord] = sum;
                if (chord.Tuplet == 3) { if (k++ % 3 != 0) inner.Add(chord); }
                else k = 0;
            }
        }
        if (inner.Count == 0) return;
        var all = bar.Staves.SelectMany(s => s).ToList();
        for (int c = all.Max(ch => ch.Column); c >= 0; c--)
        {
            var three = all.Where(ch => ch.Column == c && inner.Contains(ch)).ToList();
            var plain = all.Where(ch => ch.Column == c && ch.Tuplet == 0 && three.Any(t => Math.Abs(length[t] - length[ch]) < 0.01)).ToList();
            if (three.Count == 0 || plain.Count == 0) continue;
            var later = three.Average(ch => ch.X) < plain.Average(ch => ch.X) ? plain : three;
            foreach (var chord in all.Where(ch => ch.Column > c).Concat(later)) chord.Column++;
        }
    }

    /// <summary>
    /// When every column of the bar begins, and how long every chord lasts. Each voice says where its next chord begins
    /// (its own start plus its length as read); a column begins where most voices say. Then a chord whose read length
    /// disagrees with the column of the chord after it (or with the end of the bar) takes the length the bar gives it,
    /// when that is a length a misreading makes of the one read: half, double, with or without the dot.
    /// </summary>
    private void Settle(Bar bar, bool first, bool last)
    {
        var voices = VoicesOf(bar);
        int columns = voices.SelectMany(v => v).Select(c => c.Column).DefaultIfEmpty(-1).Max() + 1;
        if (columns == 0) return;
        // A reciting note inside a measured piece («Padre nostro»: a whole note on which a line of words is said, then
        // notes with stems): a column of nothing but stemless hollow notes, on half the staves or more, in a bar that
        // with it is longer than the piece's bars. Such a bar has no metre: it is read like a psalm tone
        var sounding = voices.SelectMany(v => v).Where(c => !c.IsRest).ToList();
        // So is a bar of nothing but stemless hollow notes in a piece whose bars are shorter than a whole note
        if (!bar.Free && BarLength < 3.99 && sounding.Count > 0 && sounding.All(c => c.Read >= 3.99 && c.Heads.All(h => h.Void && h.Stem == null)))
            bar.Free = bar.Unchecked = true;
        if (!bar.Free && columns > 1)
        {
            bool Recites(int col)
            {
                var here = sounding.Where(c => c.Column == col).ToList();
                return here.Count > 0 && here.All(c => c.Read >= 3.99 && c.Heads.All(h => h.Void && h.Stem == null))
                    && bar.Staves.Count(s => s.Any(here.Contains)) * 2 >= bar.Staves.Length;
            }
            double needed = Enumerable.Range(0, columns).Sum(col => voices.SelectMany(v => v).Where(c => c.Column == col).Select(c => c.Read).DefaultIfEmpty(0).Min());
            // (or the reciting note stands over a measured chord of the other voice, and its own voice goes on after it
            // with notes on stems: a whole note that filled its bar would have nothing of its voice after it. A bar
            // twice as long as the others is two bars whose line was not seen. Every other note must then last just
            // until the next of its voice, the columns following one another: a free bar is still written right)
            bool RecitesOver()
            {
                if (needed >= 2 * BarLength - 0.01) return false;
                var reciting = voices.Where(v => !v[0].IsRest && v[0].Read >= 3.99 && v[0].Heads.All(h => h.Void && h.Stem == null)
                    && v[0].Column == sounding.Min(c => c.Column) && sounding.Any(c => c.Column == v[0].Column && c != v[0] && c.Heads.All(h => h.Stem != null))
                    && v.Count > 1 && v.Skip(1).All(c => !c.IsRest && c.Heads.All(h => h.Stem != null))).Select(v => v[0]).ToList();
                if (reciting.Count == 0) return false;
                var begins = new double[columns + 1];
                for (int col = 0; col < columns; col++)
                    begins[col + 1] = begins[col] + voices.SelectMany(v => v).Where(c => c.Column == col).Select(c => c.Read).DefaultIfEmpty(1).Min();
                return voices.All(v => Enumerable.Range(0, v.Count - 1).All(i => reciting.Contains(v[i]) || Math.Abs(begins[v[i + 1].Column] - begins[v[i].Column] - v[i].Read) < 0.01));
            }
            if (needed > BarLength + 0.01 && (Enumerable.Range(0, columns).Any(Recites) || RecitesOver())) bar.Free = bar.Unchecked = true;
        }
        if (bar.Free)
        {
            // No metre to check against: the columns follow one another, each as long as the shortest note in it
            var begins = new double[columns + 1];
            for (int col = 0; col < columns; col++)
                begins[col + 1] = begins[col] + voices.SelectMany(v => v).Where(c => c.Column == col).Select(c => c.Read).DefaultIfEmpty(1).Min();
            bar.Length = begins[columns];
            foreach (var voice in voices)
                for (int i = 0; i < voice.Count; i++)
                {
                    voice[i].Onset = begins[voice[i].Column];
                    voice[i].Quarters = (i + 1 < voice.Count ? begins[voice[i + 1].Column] : bar.Length) - voice[i].Onset;
                }
            return;
        }
        Polymetre(bar, voices, sure: !_twoMetres, apply: true);
        // Every voice says where its next chord begins (its own start plus its length as read). Where they disagree
        // each answer is followed, and the reading of the whole bar that contradicts the fewest lengths wins: one
        // length read wrong must not drag the columns after it
        var states = new List<(double[] Onset, int Cost)> { (new double[columns], 0) };
        for (int col = 1; col < columns; col++)
        {
            var next = new List<(double[] Onset, int Cost)>();
            foreach (var (at, cost) in states)
            {
                var votes = new List<double>();
                foreach (var voice in voices)
                {
                    int i = voice.FindIndex(c => c.Column == col);
                    // A voice that begins here, after the first column, comes in after a silence: it says nothing
                    if (i > 0) votes.Add(Math.Round((at[voice[i - 1].Column] + voice[i - 1].Read) * 24) / 24);
                }
                var answers = votes.Where(v => v > at[col - 1] + 0.01).GroupBy(v => v).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Select(g => g.Key).Take(3).ToList();
                bool guessed = answers.Count == 0;
                if (guessed)
                {
                    // Nobody says: after the column before it by the shortest length that begins there, or sooner (a
                    // note squeezed in beside a chord, a sign taken for a note): each guess is tried, and the columns
                    // after it, which do have voices to say where they begin, tell which one holds
                    var prior = voices.SelectMany(v => v).Where(c => c.Column == col - 1).ToList();
                    foreach (double step in new[] { prior.Count > 0 ? prior.Min(c => c.Read) : 0.5, 1, 0.5, 0.25 })
                        if (!answers.Contains(at[col - 1] + step)) answers.Add(at[col - 1] + step);
                }
                foreach (double answer in answers)
                {
                    var onsets = (double[])at.Clone();
                    onsets[col] = answer;
                    next.Add((onsets, cost + votes.Count(v => Math.Abs(v - answer) > 0.01) + (guessed && answer != answers[0] ? 1 : 0)));
                }
            }
            states = next.OrderBy(s => s.Cost).Take(24).ToList();
        }
        double Length(double[] at)
        {
            double full = BarLength;
            // No metre: the bar is as long as most of its voices say (the piece's usual length when they are split)
            // (voices of rests only do not outvote one that sings: a single rest printed for a silent voice through an
            // upbeat of two beats is a beat short, the sung notes are not - p141)
            if (!Metered)
            {
                var sung = voices.Where(v => v.Any(c => !c.IsRest)).ToList();
                return Math.Max(at[columns - 1] + 0.125, (sung.Count > 0 ? sung : voices).GroupBy(v => at[v[^1].Column] + v[^1].Read).OrderByDescending(g => g.Count())
                    .ThenBy(g => Math.Abs(g.Key - BarLength)).First().Key);
            }
            // Voices that all end together say how long the bar is, whatever the others are (the metre changes, a
            // bar is free)
            var ends = voices.Select(v => at[v[^1].Column] + v[^1].Read).ToList();
            if (ends.Count >= 2 && ends.All(e => Math.Abs(e - ends[0]) < 0.01)) return ends[0];
            // So do three voices or more, a third of them all, that end together past the usual length while none ends
            // on it: a bar of 9/8 among bars of 6/8, a bar line that was not seen. The notes are right as they are read:
            // nothing is cut to fit
            var most = ends.GroupBy(e => Math.Round(e * 24) / 24).OrderByDescending(g => g.Count()).First();
            if (most.Key > BarLength + 0.01 && most.Count() >= 3 && most.Count() * 3 >= ends.Count && !ends.Any(e => Math.Abs(e - BarLength) < 0.01))
                return most.Key;
            // An upbeat and the bar that completes it are shorter; a bar is never shorter than what its columns need
            if (first || last) full = Math.Min(full, voices.GroupBy(v => at[v[^1].Column] + v[^1].Read).OrderByDescending(g => g.Count()).First().Key);
            return Math.Max(full, at[columns - 1] + 0.125);
        }
        // A bar longer than the piece's bars is a rare thing (a free bar, a change of metre: then the voices agree on
        // it): a reading whose last column begins past the end of the bar must be much better than the others to win
        // (where three voices or more, half of them all, do end together on the longer bar they agree on it)
        int Overflow(double[] at)
        {
            if (!Metered || first || last || at[columns - 1] <= BarLength - 0.01) return 0;
            double length = Length(at);
            int together = voices.Count(v => Math.Abs(at[v[^1].Column] + v[^1].Read - length) < 0.01);
            return together >= 3 && together * 2 >= voices.Count ? 0 : 1 + voices.Count / 2;
        }
        var onset = states.OrderBy(s => s.Cost + Overflow(s.Onset) + voices.Count(v => Math.Abs(s.Onset[v[^1].Column] + v[^1].Read - Length(s.Onset)) > 0.01)).First().Onset;
        bar.Length = Length(onset);
        bar.Unchecked = !Metered && voices.Count == 1 && Math.Abs(bar.Length - BarLength) > 0.01;
        foreach (var voice in voices)
            for (int i = 0; i < voice.Count; i++)
            {
                var chord = voice[i];
                chord.Onset = onset[chord.Column];
                double room = (i + 1 < voice.Count ? onset[voice[i + 1].Column] : bar.Length) - chord.Onset;
                if (Math.Abs(room - chord.Read) < 0.01 || room <= 0) continue;
                double ratio = room / chord.Read;
                bool slip = new[] { 0.5, 2, 1.5, 0.75, 2.0 / 3, 4.0 / 3 }.Any(r => Math.Abs(ratio - r) < 0.01);
                if (slip)
                {
                    bar.Repairs.Add(string.Create(CultureInfo.InvariantCulture, $"{chord.Read:0.###} -> {room:0.###}"));
                    chord.Quarters = room;
                }
                else if (room < chord.Read)
                {
                    // It cannot last past the next chord of its voice (or the end of the bar), yet no misreading explains
                    // the length it is cut to: something else is wrong here (a bar line not seen, a note of another
                    // voice), and the bar must not pass for one that adds up
                    chord.Quarters = room;
                    bar.Cut = true;
                    bar.Repairs.Add(string.Create(CultureInfo.InvariantCulture, $"{chord.Read:0.###} tagliata a {room:0.###}"));
                }
            }
        // A rest is printed loosely: the last rest of a voice may stand in the column of a later note of another voice
        // (an eighth rest beside the sixteenth after a dotted eighth, p124 b5), and the note before it was stretched
        // to reach it. Where the voice falls silent after that rest, and another voice comes in just when the rest
        // ends as it is read, the note keeps its length and the rest begins when it ends
        foreach (var voice in voices.Where(v => v.Count >= 2 && v[^1].IsRest && !v[^2].IsRest))
        {
            Chord rest = voice[^1], note = voice[^2];
            double end = note.Onset + note.Read + rest.Read;
            if (Math.Abs(note.Quarters - 1.5 * note.Read) > 0.01 || Math.Abs(rest.Onset - note.Onset - note.Quarters) > 0.01 || end > bar.Length - 0.01
                || !voices.Any(o => o != voice && !o[0].IsRest && Math.Abs(o[0].Onset - end) < 0.01)) continue;
            bar.Repairs.Remove(string.Create(CultureInfo.InvariantCulture, $"{note.Read:0.###} -> {note.Quarters:0.###}"));
            note.Quarters = note.Read;
            rest.Onset = note.Onset + note.Read;
        }
        // A note printed with its stem turned the other way: where the lower voice has gone over to the other staff (a
        // slanted line shows its way) the upper voice's next note may be written stem down, clear of that line, p126
        // b21. The last note of a voice that fills just the silence the other voice leaves before its next note (the
        // note before it stretched to cover it) is that voice's own - only where that makes the bar whole
        foreach (var staff in bar.Staves)
            foreach (var note in staff.Where(c => !c.IsRest && c.Voice is 1 or 2).ToList())
            {
                if (staff.Any(c => c.Voice == note.Voice && c.Onset > note.Onset)) continue;
                var other = staff.Where(c => c.Voice == 3 - note.Voice).OrderBy(c => c.Onset).ToList();
                var before = other.LastOrDefault(c => c.Onset < note.Onset);
                var after = other.FirstOrDefault(c => c.Onset > note.Onset);
                if (before == null || after == null || Math.Abs(before.Onset + before.Read - note.Onset) > 0.01
                    || Math.Abs(note.Onset + note.Read - after.Onset) > 0.01 || before.Quarters < before.Read + 0.01) continue;
                string stretch = string.Create(CultureInfo.InvariantCulture, $"{before.Read:0.###} -> {before.Quarters:0.###}");
                double stretched = before.Quarters, held = note.Quarters;
                note.Voice = 3 - note.Voice;
                before.Quarters = before.Read;
                note.Quarters = note.Read;
                bool had = bar.Repairs.Remove(stretch);
                if (!bar.IsOdd) continue;
                note.Voice = 3 - note.Voice;
                before.Quarters = stretched;
                note.Quarters = held;
                if (had) bar.Repairs.Add(stretch);
            }
    }

    /// <summary>
    /// Two metres at once (the choir in 3/4 over an organ in 9/8): a beat of the one lasts as long as a dotted beat of
    /// the other. Seen when voices that fill their bar stand on some staves with one sum and on other staves with one
    /// and a half times as much, and the columns they share fall at the same moment once the shorter ones are
    /// stretched: then every length on the staves of the shorter metre is half as long again.
    /// </summary>
    /// <param name="sure">Two voices of the longer metre must show it; otherwise one is enough when three of the shorter fall in step.</param>
    /// <param name="apply">Stretch the lengths (false: only say whether the bar is written so).</param>
    private static bool Polymetre(Bar bar, List<List<Chord>> voices, bool sure, bool apply)
    {
        if (voices.Count == 0) return false;
        // (the column most voices begin in: a sign taken for a note before it must not hide the bar's beginning)
        int start = voices.GroupBy(v => v[0].Column).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key;
        var full = voices.Where(v => v[0].Column == start).Select(v => (Voice: v, Sum: Math.Round(v.Sum(c => c.Read) * 24) / 24)).ToList();
        // (in a piece known to be written so, the voices of the shorter metre may all hold one note for the whole bar - the
        // choir's last chord, the pedal alone under the hands: no other column of theirs can fall in or out of step, and
        // two voices of the longer metre that agree are enough, p233)
        bool Held(IEnumerable<(List<Chord> Voice, double Sum)> group) => !sure && group.All(v => v.Voice.Count == 1 && !v.Voice[0].IsRest);
        foreach (var shorter in full.GroupBy(v => v.Sum).Where(g => g.Count() >= 2 || Held(g)).OrderByDescending(g => g.Count()))
        {
            var longer = full.Where(v => Math.Abs(v.Sum - 1.5 * shorter.Key) < 0.01).ToList();
            if (longer.Count < (sure ? 2 : 1)) continue;
            bool held = Held(shorter) && longer.Count >= 2;
            // (a staff that shows the longer metre in one voice is of that metre: its other voice was read short)
            var slow = bar.Staves.Where(s => shorter.Any(v => s.Contains(v.Voice[0])) && !longer.Any(v => s.Contains(v.Voice[0]))).ToList();
            var when = new Dictionary<int, double>();
            bool agree = true;
            foreach (var (voice, _) in longer)
            {
                double at = 0;
                foreach (var chord in voice)
                {
                    // (a rest is printed where there is room for it, not always in the column of its moment)
                    if (!chord.IsRest && when.TryGetValue(chord.Column, out double seen) && Math.Abs(seen - at) > 0.01) agree = false;
                    if (!chord.IsRest) when[chord.Column] = at;
                    at += chord.Read;
                }
            }
            // (a voice of the shorter metre read wrong falls out of step: most of them must fall in)
            int inStep = 0, outOfStep = 0;
            foreach (var voice in shorter.Select(v => v.Voice))
            {
                double at = 0;
                int shared = 0;
                bool fits = true;
                foreach (var chord in voice)
                {
                    if (when.TryGetValue(chord.Column, out double seen))
                    {
                        if (Math.Abs(seen - 1.5 * at) > 0.01) fits &= chord.IsRest;
                        else if (chord.Column > start) shared++;
                    }
                    at += chord.Read;
                }
                if (!fits) outOfStep++;
                else if (shared > 0) inStep++;
            }
            if (!agree || !held && (inStep < (longer.Count >= 2 ? 2 : 3) || inStep <= outOfStep)) continue;
            if (!apply) return true;
            foreach (var chord in slow.SelectMany(s => s)) chord.Read = chord.Quarters = chord.Read * 1.5;
            bar.Repairs.Add(string.Create(CultureInfo.InvariantCulture, $"due tempi insieme: {shorter.Key:0.###} dura {1.5 * shorter.Key:0.###}"));
            return true;
        }
        return false;
    }

    /// <summary>The voices of a bar, each from left to right.</summary>
    private static List<List<Chord>> VoicesOf(Bar bar) =>
        bar.Staves.SelectMany(s => s.GroupBy(c => c.Voice).Select(v => v.OrderBy(c => c.X).ToList())).ToList();

    private static readonly (double Quarters, string Type, int Dots)[] Values =
    [
        (6, "whole", 1), (4, "whole", 0), (3, "half", 1), (2, "half", 0), (1.5, "quarter", 1), (1, "quarter", 0),
        (0.75, "eighth", 1), (0.5, "eighth", 0), (0.375, "16th", 1), (0.25, "16th", 0), (0.125, "32nd", 0),
    ];

    /// <summary>The piece as MusicXML: one part for every staff (the two staves of a keyboard are one part), two voices a staff (stems up, stems down).</summary>
    public XDocument ToMusicXml(string title)
    {
        const int Divisions = 24;   // a third of a 32nd note: triplets too are whole numbers
        var list = new XElement("part-list");
        var root = new XElement("score-partwise", new XAttribute("version", "3.1"), new XElement("work", new XElement("work-title", title)), list);
        var (beats, beatType) = BarLength % 1 == 0 ? ((int)BarLength, 4) : BarLength * 2 % 1 == 0 ? ((int)(BarLength * 2), 8) : ((int)Math.Round(BarLength * 4), 16);
        if (BeatType > 0 && BarLength * BeatType / 4 % 1 == 0) (beats, beatType) = ((int)(BarLength * BeatType / 4), BeatType);
        var parts = Bars.Count == 0 ? [] : Parts();
        for (int g = 0; g < parts.Count; g++)
        {
            var (first, count) = parts[g];
            string id = "P" + (g + 1).ToString(CultureInfo.InvariantCulture);
            list.Add(new XElement("score-part", new XAttribute("id", id), new XElement("part-name", "Part " + (g + 1).ToString(CultureInfo.InvariantCulture))));
            var part = new XElement("part", new XAttribute("id", id));
            // The notes a tie is running into: (voice, staff position) of the head that began it
            var tiedInto = new HashSet<(int Voice, int Step)>();
            double declared = BarLength;   // the length the last time signature written says
            for (int m = 0; m < Bars.Count; m++)
            {
                var bar = Bars[m];
                var measure = new XElement("measure", new XAttribute("number", (m + 1).ToString(CultureInfo.InvariantCulture)));
                // Where the bar is printed, as wide as on the page (tenths of a staff space): the words are set under
                // the notes by it, and the canto editor turns the page with it
                if (bar.Interline > 0) measure.Add(new XAttribute("width", Tenths((bar.Right - bar.Left) * 10 / bar.Interline)));
                if (m > 0 && bar.Page != Bars[m - 1].Page) measure.Add(new XElement("print", new XAttribute("new-page", "yes")));
                else if (m > 0 && bar.System != Bars[m - 1].System) measure.Add(new XElement("print", new XAttribute("new-system", "yes")));
                if (m == 0)
                {
                    var attributes = new XElement("attributes", new XElement("divisions", Divisions), new XElement("key", new XElement("fifths", FifthsOf(bar, first))),
                        new XElement("time", new XElement("beats", beats), new XElement("beat-type", beatType)));
                    // (a keyboard: two staves in one part, each with its clef)
                    if (count > 1) attributes.Add(new XElement("staves", count));
                    for (int s = 0; s < count; s++)
                    {
                        attributes.Add(ClefElement(ClefOf(bar, first + s), count > 1 ? s + 1 : 0, OctaveLower.Contains(first + s)));
                    }
                    // (an instrument in B flat: the notes stay as printed, and the part says how far off it sounds)
                    if (count == 1 && Transposed(first) is var semitones && semitones != 0)
                        attributes.Add(new XElement("transpose", new XElement("diatonic", semitones / 2), new XElement("chromatic", semitones)));
                    measure.Add(attributes);
                }
                // A bar of another length inside the piece (the metre changes, a bar is free): its length is said as a
                // time signature that is not printed, and the piece's own comes back with the next full bar
                bool shortEnd = (m == 0 || m == Bars.Count - 1) && bar.Length < declared - 0.01;   // an upbeat, the bar that completes it
                if ((m > 0 || bar.Length > declared) && !shortEnd && Math.Abs(bar.Length - declared) > 0.01)
                {
                    declared = bar.Length;
                    bool own = Math.Abs(bar.Length - BarLength) < 0.01;
                    int units = (int)Math.Round(bar.Length * 8), type = 32;
                    while (units % 2 == 0 && type > 4) { units /= 2; type /= 2; }
                    var time = own ? new XElement("time", new XElement("beats", beats), new XElement("beat-type", beatType))
                        : new XElement("time", new XAttribute("print-object", "no"), new XElement("beats", units), new XElement("beat-type", type));
                    measure.Add(new XElement("attributes", time));
                }
                // (the key or a staff's clef changes with this system: said where it happens)
                var clefChanges = new XElement("attributes");
                if (m > 0 && FifthsOf(bar, first) != FifthsOf(Bars[m - 1], first)) clefChanges.Add(new XElement("key", new XElement("fifths", FifthsOf(bar, first))));
                for (int s = 0; m > 0 && s < count; s++)
                {
                    char now = ClefOf(bar, first + s);
                    if (now == ClefOf(Bars[m - 1], first + s)) continue;
                    clefChanges.Add(ClefElement(now, count > 1 ? s + 1 : 0, OctaveLower.Contains(first + s)));
                }
                if (clefChanges.HasElements) measure.Add(clefChanges);
                if (bar.RepeatStart || bar.EndingStart > 0)
                {
                    var left = new XElement("barline", new XAttribute("location", "left"));
                    if (bar.RepeatStart) left.Add(new XElement("bar-style", "heavy-light"));
                    if (bar.EndingStart > 0) left.Add(new XElement("ending", new XAttribute("number", bar.EndingStart), new XAttribute("type", "start")));
                    if (bar.RepeatStart) left.Add(new XElement("repeat", new XAttribute("direction", "forward")));
                    measure.Add(left);
                }
                int total = (int)Math.Round(bar.Length * Divisions);
                bool written = false;   // something of this bar is in the file already: the next voice goes back to its start
                for (int s = 0; s < count; s++)
                {
                    int p = first + s, staff = count > 1 ? s + 1 : 0;
                    var chords = p < bar.Staves.Length ? bar.Staves[p] : [];
                    // A sharp, flat or natural holds for its note (its line or space, in the clef that holds there) to the end of the bar
                    var held = new Dictionary<string, int>();
                    foreach (var head in chords.OrderBy(c => c.Onset).SelectMany(c => c.Heads))
                    {
                        string note = NameOf(head.Step, ClefOf(bar, p, head));
                        if (head.Accidental is { } sign) held[note] = sign;
                        head.Alter = held.TryGetValue(note, out int alter) ? alter : KeyAlter(note[0], FifthsOf(bar, p));
                    }
                    var voices = chords.GroupBy(c => c.Voice).OrderBy(v => v.Key).ToList();
                    if (voices.Count == 0)
                    {
                        if (written) measure.Add(new XElement("backup", new XElement("duration", total)));
                        measure.Add(Rest(total, 1 + 4 * s, staff, whole: true));
                        written = true;
                    }
                    foreach (var voice in voices)
                    {
                        // (the voices of the lower staff of a keyboard are numbered from 5, as music programs do)
                        int number = voice.Key + 4 * s;
                        if (written) measure.Add(new XElement("backup", new XElement("duration", total)));
                        written = true;
                        int cursor = 0;
                        foreach (var chord in voice.OrderBy(c => c.Onset))
                        {
                            int start = (int)Math.Round(chord.Onset * Divisions), length = Math.Max(1, (int)Math.Round(chord.Quarters * Divisions));
                            if (start > cursor) measure.Add(Rest(start - cursor, number, staff));
                            start = Math.Max(start, cursor);
                            length = Math.Min(length, total - start);
                            if (length <= 0) continue;
                            if (chord.IsRest) { measure.Add(Rest(length, number, staff)); cursor = start + length; continue; }
                            // (a note of a tuplet is written with the value printed, three in the time of two)
                            bool tuplet = chord.Tuplet > 0 && Math.Abs(chord.Quarters - chord.Read) < 0.01;
                            var value = Values.FirstOrDefault(x => Math.Abs(x.Quarters * Divisions - (tuplet ? (double)length * chord.Tuplet / chord.TupletOf : length)) < 0.01, (Quarters: 0, Type: "", Dots: 0));
                            for (int k = 0; k < chord.Heads.Count; k++)
                            {
                                var head = chord.Heads[k];
                                bool stop = tiedInto.Remove((number, head.Step));
                                if (head.Tied) tiedInto.Add((number, head.Step));
                                string name = NameOf(head.Step, ClefOf(bar, p, head));
                                var note = new XElement("note");
                                // (the left edge of the head, as the file of a printed score says it: the head is 12 tenths wide)
                                if (bar.Interline > 0) note.Add(new XAttribute("default-x", Tenths((chord.X - bar.Left) * 10 / bar.Interline - 6)));
                                if (k > 0) note.Add(new XElement("chord"));
                                var pitch = new XElement("pitch", new XElement("step", name[..1]));
                                if (head.Alter != 0) pitch.Add(new XElement("alter", head.Alter));
                                // (the tenor's treble clef with its 8: an octave under what the clef says)
                                bool lower = OctaveLower.Contains(p) && ClefOf(bar, p, head) == 'G';
                                pitch.Add(new XElement("octave", lower ? (int.Parse(name[1..], CultureInfo.InvariantCulture) - 1).ToString(CultureInfo.InvariantCulture) : name[1..]));
                                note.Add(pitch, new XElement("duration", length));
                                if (stop) note.Add(new XElement("tie", new XAttribute("type", "stop")));
                                if (head.Tied) note.Add(new XElement("tie", new XAttribute("type", "start")));
                                note.Add(new XElement("voice", number));
                                if (value.Type.Length > 0) note.Add(new XElement("type", value.Type));
                                for (int d = 0; d < value.Dots; d++) note.Add(new XElement("dot"));
                                if (tuplet) note.Add(new XElement("time-modification", new XElement("actual-notes", chord.Tuplet), new XElement("normal-notes", chord.TupletOf)));
                                note.Add(new XElement("stem", voice.Key == 1 ? "up" : "down"));
                                if (staff > 0) note.Add(new XElement("staff", staff));
                                measure.Add(note);
                            }
                            cursor = start + length;
                        }
                        if (cursor < total) measure.Add(Rest(total - cursor, number, staff));
                    }
                }
                if (bar.RepeatEnd || bar.EndingStop > 0)
                {
                    var right = new XElement("barline", new XAttribute("location", "right"));
                    if (bar.RepeatEnd || m == Bars.Count - 1) right.Add(new XElement("bar-style", "light-heavy"));
                    if (bar.EndingStop > 0) right.Add(new XElement("ending", new XAttribute("number", bar.EndingStop), new XAttribute("type", bar.EndingStop == 1 ? "stop" : "discontinue")));
                    if (bar.RepeatEnd) right.Add(new XElement("repeat", new XAttribute("direction", "backward")));
                    measure.Add(right);
                }
                else if (m == Bars.Count - 1) measure.Add(new XElement("barline", new XAttribute("location", "right"), new XElement("bar-style", "light-heavy")));
                part.Add(measure);
            }
            root.Add(part);
        }
        return new XDocument(new XDeclaration("1.0", "UTF-8", null), root);

        static string Tenths(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

        static XElement Rest(int length, int voice, int staff, bool whole = false)
        {
            var rest = new XElement("note", whole ? new XElement("rest", new XAttribute("measure", "yes")) : new XElement("rest"),
                new XElement("duration", length), new XElement("voice", voice));
            var value = Values.FirstOrDefault(x => Math.Abs(x.Quarters * Divisions - length) < 0.01, (Quarters: 0, Type: "", Dots: 0));
            if (!whole && value.Type.Length > 0) rest.Add(new XElement("type", value.Type));
            if (!whole) for (int d = 0; d < value.Dots; d++) rest.Add(new XElement("dot"));
            if (staff > 0) rest.Add(new XElement("staff", staff));
            return rest;
        }
    }

    /// <summary>What the key signature does to a note name: sharps come in the order F C G D A E B, flats the other way.</summary>
    internal static int KeyAlter(char letter, int fifths)
    {
        const string Sharps = "FCGDAEB";
        int at = Sharps.IndexOf(letter);
        return fifths > 0 && at < fifths ? 1 : fifths < 0 && 6 - at < -fifths ? -1 : 0;
    }

    /// <summary>Name of a staff position: the bottom line is E4 in treble clef, G2 in bass clef.</summary>
    /// <summary>
    /// The note on the bottom line of a staff in a clef, counted in steps from C0: E4 in treble 'G', G2 in bass 'F', F3 in
    /// alto 'A' (the C clef on the middle line), D3 in tenor 'T' (the C clef on the fourth line); -1 for no clef.
    /// </summary>
    internal static int BottomLine(char clef) => clef switch { 'G' => 4 * 7 + 2, 'F' => 2 * 7 + 4, 'A' => 3 * 7 + 3, 'T' => 3 * 7 + 1, _ => -1 };

    /// <summary>The name of a clef in the listings.</summary>
    internal static string ClefName(char clef) => clef switch { 'G' => "violino", 'F' => "basso", 'A' => "contralto", 'T' => "tenore", _ => "do" };

    internal static string NameOf(int step, char clef)
    {
        int index = (BottomLine(clef) is >= 0 and var bottom ? bottom : BottomLine('F')) + step;
        return string.Create(CultureInfo.InvariantCulture, $"{"CDEFGAB"[((index % 7) + 7) % 7]}{(int)Math.Floor(index / 7.0)}");
    }

    /// <summary>The piece as text, bar by bar: for every staff its voices with when each chord begins and how long it lasts.</summary>
    /// <param name="places">Also where each bar is printed (system, columns) and whether it adds up: for the test bench.</param>
    public string Describe(bool places = false)
    {
        var text = new System.Text.StringBuilder();
        text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{Bars.Count} battute di {BarLength:0.###} quarti{(BeatType > 0 ? $", tempo {BarLength * BeatType / 4:0.##}/{BeatType}" : ", senza tempo")}"));
        for (int p = 0; p < Fifths.Count; p++)
            if (Transposed(p) != 0) text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"rigo {p + 1}: strumento traspositore, suona {Transposed(p)} semitoni"));
        for (int m = 0; m < Bars.Count; m++)
        {
            var bar = Bars[m];
            text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"battuta {m + 1} ({bar.Length:0.###}){(bar.RepeatStart ? " |:" : "")}{(bar.RepeatEnd ? " :|" : "")}{(bar.EndingStart > 0 ? $" [{bar.EndingStart}." : "")}{(bar.EndingStop > 0 ? $" {bar.EndingStop}.]" : "")}{(bar.Repairs.Count > 0 ? "  corretto: " + string.Join(", ", bar.Repairs) : "")}{(places ? $"  [s{bar.System + 1} x{bar.Left:0}-{bar.Right:0}{(bar.IsOdd ? " non torna" : bar.Unchecked ? " libera" : "")}]" : "")}"));
            for (int p = 0; p < bar.Staves.Length; p++)
                foreach (var voice in bar.Staves[p].GroupBy(c => c.Voice).OrderBy(g => g.Key))
                    text.AppendLine($"  rigo {p + 1} voce {voice.Key}: " + string.Join(" ", voice.OrderBy(c => c.Onset).Select(c =>
                        string.Create(CultureInfo.InvariantCulture, $"{(c.IsRest ? "p" : string.Join("+", c.Heads.Select(h => NameOf(h.Step, ClefOf(bar, p, h)) + (h.Accidental switch { 1 => "#", -1 => "b", 0 => "n", _ => "" }) + (h.Tied ? "~" : ""))))}:{c.Quarters:0.###}{(Environment.GetEnvironmentVariable("RIPIENO_INIZI") == "1" ? $"@{c.Onset:0.###}" : "")}"))));
        }
        return text.ToString();
    }
}
