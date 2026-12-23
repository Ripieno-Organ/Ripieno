namespace Ripieno.Player.Engine.Score;

public static partial class MelodyAccompaniment
{
    private sealed record Key(int Tonic, bool Minor);

    /// <summary>A beat of the piece: the chord may change at its start. <see cref="Strength"/> 2 = first of the bar, 1 = its middle, 0 = weak.</summary>
    private sealed record Slot(int Start, int Length, int Strength)
    {
        public int End => Start + Length;
        /// <summary>The melody notes heard in the beat, in order.</summary>
        public List<int> Notes { get; } = [];
        /// <summary>The note a phrase rests on begins here: a cadence.</summary>
        public bool Cadence { get; set; }
        /// <summary>The last note of the piece begins here (or is held over it).</summary>
        public bool Final { get; set; }
        /// <summary>The first beat of a phrase: the organ strikes its chord again.</summary>
        public bool PhraseStart { get; set; }
    }

    /// <summary>A chord: root (pitch class) and kind (0 major, 1 minor, 2 dominant seventh).</summary>
    private sealed record Harmony(int Root, int Kind)
    {
        public int[] Tones { get; } = Kind switch
        {
            0 => [Root, (Root + 4) % 12, (Root + 7) % 12],
            1 => [Root, (Root + 3) % 12, (Root + 7) % 12],
            _ => [Root, (Root + 4) % 12, (Root + 7) % 12, (Root + 10) % 12],
        };
        public int Third => Tones[1];
        public bool Has(int pitch) => Array.IndexOf(Tones, Pc(pitch)) >= 0;
    }

    private static readonly Harmony[] Every =
        (from kind in new[] { 0, 1, 2 } from root in Enumerable.Range(0, 12) select new Harmony(root, kind)).ToArray();

    /// <summary>
    /// Major or its relative minor, the two keys of the signature: how the notes weigh on each (Krumhansl's profiles),
    /// the note the tune ends on, the raised leading note of the minor.
    /// </summary>
    private static Key KeyOf(Tune tune)
    {
        int major = Pc(tune.Fifths * 7), minor = (major + 9) % 12;
        if (tune.MinorWritten) return new Key(minor, true);
        var weight = new double[12];
        foreach (var n in tune.Notes) weight[Pc(n.Midi)] += n.Length;
        int last = Pc(tune.Notes[^1].Midi);
        double asMajor = Liturgy.KeyFinder.Fit(weight, major, minor: false) + (last == major ? 0.25 : last == (major + 4) % 12 || last == (major + 7) % 12 ? 0.05 : 0);
        double asMinor = Liturgy.KeyFinder.Fit(weight, minor, minor: true) + (last == minor ? 0.25 : 0) + (weight[(minor + 11) % 12] > 0 ? 0.3 : 0);
        return asMinor > asMajor ? new Key(minor, true) : new Key(major, false);
    }

    /// <summary>The beat of a bar in units: the quarter of 4/4, the half of 2/2, the dotted quarter of 6/8, the whole bar of 3/8.</summary>
    private static int BeatOf(Bar bar, int quarter)
    {
        int unit = quarter * 4 / bar.BeatType;
        return bar.BeatType >= 8 && bar.Beats % 3 == 0 ? unit * 3 : unit;
    }

    /// <summary>The beats of the piece, bar by bar (a pickup bar counts from its end), with the phrases marked on them.</summary>
    private static List<Slot> Slots(Tune tune)
    {
        var slots = new List<Slot>();
        for (int b = 0; b < tune.Bars.Count; b++)
        {
            var bar = tune.Bars[b];
            if (bar.Length <= 0) continue;
            int beat = Math.Max(1, BeatOf(bar, tune.Quarter)), nominal = bar.Beats * tune.Quarter * 4 / bar.BeatType;
            int perBar = Math.Max(1, nominal / beat);
            // A first bar shorter than the measure is a pickup: its beats are the last ones of a bar
            int offset = b == 0 && bar.Length < nominal ? nominal - bar.Length : 0;
            for (int at = offset - offset % beat; at < offset + bar.Length; at += beat)
            {
                int from = Math.Max(at, offset), to = Math.Min(at + beat, offset + bar.Length);
                int place = at / beat % perBar;
                int strength = place == 0 ? 2 : perBar >= 4 && perBar % 2 == 0 && place == perBar / 2 || perBar == 2 ? 1 : 0;
                slots.Add(new Slot(bar.Start + from - offset, to - from, strength));
            }
        }
        var notes = tune.Notes;
        int s = 0;
        for (int i = 0; i < notes.Count; i++)
        {
            while (s < slots.Count - 1 && slots[s].End <= notes[i].Start) s++;
            for (int k = s; k < slots.Count && slots[k].Start < notes[i].End; k++) slots[k].Notes.Add(i);
        }
        foreach (int i in PhraseEnds(notes, Math.Max(1, BeatOf(tune.Bars[0], tune.Quarter))))
        {
            bool last = i == notes.Count - 1;
            var arrival = slots.LastOrDefault(x => x.Start <= notes[i].Start) ?? slots[0];
            arrival.Cadence = true;
            if (last) foreach (var x in slots.Where(x => x.Start >= arrival.Start)) x.Final = true;
            else if (slots.LastOrDefault(x => x.Start <= notes[i + 1].Start) is { } first) first.PhraseStart = true;
        }
        return slots;
    }

    /// <summary>
    /// The notes a phrase rests on (their indices, the last note always): a long note, or one followed by a rest, some
    /// beats after the phrase began.
    /// </summary>
    private static List<int> PhraseEnds(List<Sung> notes, int beat)
    {
        var ends = new List<int>();
        int phraseStart = notes[0].Start;
        for (int i = 0; i < notes.Count; i++)
        {
            bool last = i == notes.Count - 1;
            int gap = last ? 0 : notes[i + 1].Start - notes[i].End;
            if (!last && !((notes[i].Length >= 2 * beat || gap >= beat / 2 && gap > 0) && notes[i].End - phraseStart >= 6 * beat)) continue;
            ends.Add(i);
            if (!last) phraseStart = notes[i + 1].Start;
        }
        return ends;
    }

    /// <summary>
    /// The bars of an introduction as an organist gives it (17 Nov 2026, user: the made-up one «non viene bene»): the first
    /// phrase of the stanza and its last one, so the people hear how the hymn begins and how it ends, on the tonic; the
    /// last phrase alone when the two would be the whole stanza or more than eight bars. Whole bars of the score between
    /// <paramref name="fromBar"/> and <paramref name="toBar"/> (1-based), for <see cref="MusicXmlEdit.PrependBars(byte[], IReadOnlyList{ValueTuple{int, int}})"/>;
    /// empty when the score has no melody there.
    /// </summary>
    public static IReadOnlyList<(int From, int Count)> IntroBars(byte[] music, int fromBar, int toBar)
    {
        var root = StanzaWords.Parse(music).Root!;
        var tune = Read(Parts(root).First(p => p.Part.Descendants().Any(e => e.Name.LocalName == "pitch")).Part);
        int first = Math.Max(1, fromBar), last = Math.Min(tune.Bars.Count, toBar);
        if (last < first) return [];
        int from = tune.Bars[first - 1].Start, to = tune.Bars[last - 1].Start + tune.Bars[last - 1].Length;
        var notes = tune.Notes.Where(n => n.Start >= from && n.Start < to).ToList();
        if (notes.Count == 0) return [];
        int BarOf(int time) => 1 + tune.Bars.FindLastIndex(b => b.Start <= time);
        bool OnBar(int time) => tune.Bars.Any(b => b.Start == time);
        var ends = PhraseEnds(notes, Math.Max(1, BeatOf(tune.Bars[first - 1], tune.Quarter)));
        // The last phrase from its first whole bar (its upbeat stays in the bar before, with the end of another phrase)
        int closeNote = ends.Count >= 2 ? ends[^2] + 1 : 0;
        int closeFrom = BarOf(notes[closeNote].Start) + (closeNote > 0 && !OnBar(notes[closeNote].Start) ? 1 : 0);
        int closeTo = Math.Min(last, BarOf(notes[^1].End - 1));
        if (closeFrom > closeTo) closeFrom = closeTo;
        var close = (From: closeFrom, Count: closeTo - closeFrom + 1);
        if (close.Count > 8) close = (closeTo - 3, 4);
        if (ends.Count < 3) return [close];
        int openTo = BarOf(notes[ends[0]].End - 1);
        var open = (From: first, Count: openTo - first + 1);
        return open.From + open.Count > close.From || open.Count + close.Count > 8 ? [close] : [open, close];
    }

    /// <summary>How well a chord sits in the key by itself: the main degrees first, borrowed chords at a price, the rest almost never.</summary>
    private static double Standing(Harmony h, Key key)
    {
        int degree = (h.Root - key.Tonic + 12) % 12;
        if (!key.Minor)
            return (degree, h.Kind) switch
            {
                (0, 0) => -0.5, (7, 0) => -0.3, (7, 2) => 0.2, (5, 0) => -0.3, (2, 1) => -0.1, (9, 1) => -0.15, (4, 1) => 0.4,
                (2, 0) or (2, 2) => 1.2,                 // the dominant of the dominant
                (4, 0) or (4, 2) or (9, 0) or (9, 2) or (0, 2) => 1.5,
                (10, 0) => 1.5, (5, 1) => 2,
                _ => 4,
            };
        return (degree, h.Kind) switch
        {
            (0, 1) => -0.5, (7, 0) => -0.3, (7, 2) => 0.2, (5, 1) => -0.3, (3, 0) => -0.15, (8, 0) => -0.1, (10, 0) => 0, (7, 1) => 0.5,
            (10, 2) => 1,                                // the dominant of the relative major
            (5, 0) or (0, 0) or (0, 2) => 1.5,
            _ => 4,
        };
    }

    /// <summary>How the melody of a beat sits on a chord: its notes on the beat belong to it, the others pass by step.</summary>
    private static double Fits(Harmony h, Slot slot, Tune tune)
    {
        double cost = 0;
        var notes = tune.Notes;
        foreach (int i in slot.Notes)
        {
            var n = notes[i];
            if (h.Has(n.Midi)) continue;
            double share = (double)(Math.Min(n.End, slot.End) - Math.Max(n.Start, slot.Start)) / slot.Length;
            bool stepIn = i > 0 && Math.Abs(notes[i - 1].Midi - n.Midi) is 1 or 2 && notes[i - 1].End == n.Start;
            bool stepOut = i + 1 < notes.Count && Math.Abs(notes[i + 1].Midi - n.Midi) is 1 or 2;
            if (n.Start <= slot.Start)
                // On the beat: a leaning note that resolves by step inside the beat is let through, anything else is a wrong chord
                cost += stepOut && share <= 0.5 && h.Has(notes[i + 1].Midi) ? 1.0 : 3 + 2 * share;
            else
                cost += stepIn && stepOut ? 0.3 * share : stepIn || stepOut ? 0.8 : 2;
        }
        return cost;
    }

    /// <summary>The price of going from one chord to the next at a beat: changes on the strong beats, roots falling by fifths, sevenths resolved.</summary>
    private static double Step(Harmony a, Harmony b, Slot slot, Key key)
    {
        // A new bar likes a new chord, and a chord held under a melody that moves on is a little dull
        if (a == b) return slot.Final ? 0 : slot.Strength == 2 ? 0.3 : slot.Notes.Count > 0 ? 0.12 : 0;
        if (slot.Final && !slot.Cadence) return 50;                          // the last chord is held to the end
        if (a.Root == b.Root && a.Kind == 0 && b.Kind == 2) return 0.2;      // the seventh added to the same chord
        double cost = slot.Strength switch { 2 => 0.2, 1 => 0.5, _ => 1.0 };
        int motion = (b.Root - a.Root + 12) % 12;
        cost += motion switch { 5 => -0.5, 7 => 0.1, 1 or 2 => -0.1, 10 or 11 => 0.3, 8 or 9 => -0.1, 3 or 4 => 0.3, 6 => 0.8, _ => 0.5 };
        if (a.Kind == 2 && motion is not (5 or 1 or 2)) cost += 2.5;         // a seventh resolves
        // The dominant does not fall back on the subdominant
        if ((a.Root - key.Tonic + 12) % 12 == 7 && (b.Root - key.Tonic + 12) % 12 == 5) cost += 0.6;
        return cost;
    }

    /// <summary>The key's own chord, as the one instance of <see cref="Every"/> (chords are compared by instance).</summary>
    private static Harmony TonicOf(Key key) => Every.First(h => h.Root == key.Tonic && h.Kind == (key.Minor ? 1 : 0));

    /// <summary>The chord of every beat, chosen together over the whole piece (cheapest path).</summary>
    private static Harmony[] Choose(List<Slot> slots, Tune tune, Key key)
    {
        int n = slots.Count, t = Every.Length;
        var tonic = TonicOf(key);
        bool endsOnTonic = tonic.Has(tune.Notes[^1].Midi);
        var cost = new double[n, t];
        var from = new int[n, t];
        for (int k = 0; k < n; k++)
            for (int c = 0; c < t; c++)
            {
                var h = Every[c];
                int degree = (h.Root - key.Tonic + 12) % 12;
                double own = Standing(h, key) + Fits(h, slots[k], tune);
                if (slots[k].Final) own += endsOnTonic && h != tonic ? 20 : 0;
                else if (slots[k].Cadence)
                    own += h == tonic ? -1.0 : degree == 7 && h.Kind == 0 ? -0.8 : degree == 7 ? 0.6 : degree == (key.Minor ? 8 : 9) ? -0.2 : degree == 5 ? 0 : 1;
                if (k == 0) { cost[k, c] = own + (h == tonic ? -0.5 : degree == 7 ? -0.3 : 0); continue; }
                double best = double.MaxValue;
                for (int b = 0; b < t; b++)
                {
                    double v = cost[k - 1, b] + Step(Every[b], h, slots[k], key);
                    if (v < best) { best = v; from[k, c] = b; }
                }
                cost[k, c] = best + own;
            }
        var path = new Harmony[n];
        int at = Enumerable.Range(0, t).MinBy(c => cost[n - 1, c]);
        for (int k = n - 1; k >= 0; k--)
        {
            path[k] = Every[at];
            if (k > 0) at = from[k, at];
        }
        return path;
    }
}
