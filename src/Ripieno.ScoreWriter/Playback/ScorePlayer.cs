using System.Diagnostics;
using Ripieno.ScoreWriter.Model;

namespace Ripieno.ScoreWriter.Playback;

/// <summary>One key going down or up: on staff <see cref="Staff"/>, at <see cref="Tick"/> from the start played.</summary>
public sealed record ScoreKey(long Tick, bool On, int Staff, int Midi, int Measure);

/// <summary>
/// Plays a score as keys going down and up on a background thread; the page sends them to the organ (each staff to the
/// keyboard it belongs to). Ported from Score Creator's MidiPlayer, which played on Windows' own synthesizer.
/// </summary>
public sealed class ScorePlayer
{
    /// <summary>How much longer than written a moment under a fermata is held.</summary>
    public const double FermataStretch = 1.75;

    private CancellationTokenSource? _cts;

    public bool IsPlaying => _cts != null;

    private Stopwatch? _clock;
    private List<PlayedBar> _bars = [];
    private double _msPerTick = 1;

    /// <summary>
    /// Where the playing has got to: the bar and the tick inside it (for the bar that runs over the page), null when not
    /// playing. Read from the window's thread; computed from the clock, so it moves smoothly between the keys.
    /// The tick is the written one: a bar held longer by a fermata still runs from its start to its end.
    /// </summary>
    public (int Measure, double Tick)? Position
    {
        get
        {
            if (_cts == null || _clock is not { } clock) return null;
            var bars = _bars;
            if (bars.Count == 0) return null;
            double tick = clock.Elapsed.TotalMilliseconds / _msPerTick;
            int i = bars.Count - 1;
            while (i > 0 && bars[i].Start > tick) i--;
            return (bars[i].Measure, bars[i].Warp.Back(tick - bars[i].Start));
        }
    }
    /// <summary>The bar being played (from the playing thread): the bar's real index, also when a repeat plays it again.</summary>
    public event Action<int>? MeasureChanged;
    /// <summary>Ended or stopped (from the playing thread): every key it pressed is already up.</summary>
    public event Action? Stopped;

    /// <summary>Plays from <paramref name="fromMeasure"/>; <paramref name="key"/> is called for every key (from the playing thread).</summary>
    public void Play(Score sc, int fromMeasure, Action<ScoreKey> key)
    {
        Stop();
        var events = Build(sc, fromMeasure, out var bars);
        var measureStarts = bars.Select(b => (b.Start, b.Measure)).ToList();
        var cts = new CancellationTokenSource();
        _cts = cts;
        double msPerTick = MsPerTick(sc);
        var sw = new Stopwatch();
        _bars = bars; _msPerTick = msPerTick; _clock = sw;
        StartedAt = 0;
        Task.Run(() =>
        {
            StartedAt = Stopwatch.GetTimestamp();
            sw.Start();
            var down = new HashSet<(int Staff, int Midi)>();
            int mi = 0;
            try
            {
                foreach (var e in events)
                {
                    double due = e.Tick * msPerTick;
                    while (sw.Elapsed.TotalMilliseconds < due)
                    {
                        if (cts.IsCancellationRequested) return;
                        while (mi < measureStarts.Count && measureStarts[mi].Start * msPerTick <= sw.Elapsed.TotalMilliseconds)
                            MeasureChanged?.Invoke(measureStarts[mi++].Measure);
                        double left = due - sw.Elapsed.TotalMilliseconds;
                        Thread.Sleep(left > 3 ? 2 : 0);
                    }
                    if (cts.IsCancellationRequested) return;
                    if (e.On) down.Add((e.Staff, e.Midi)); else down.Remove((e.Staff, e.Midi));
                    key(e);
                }
                Thread.Sleep(300);
            }
            finally
            {
                foreach (var (staff, midi) in down) key(new ScoreKey(0, false, staff, midi, 0));
                if (_cts == cts) _cts = null;
                Stopped?.Invoke();
            }
        });
    }

    /// <summary>
    /// When the playing clock started (<see cref="Stopwatch.GetTimestamp"/>), 0 before it has: a take recorded over the
    /// music puts its words on the same clock as the notes (dictation, 19 Dec 2026).
    /// </summary>
    public long StartedAt { get; private set; }

    /// <summary>Milliseconds per written tick at the piece's tempo: the one place the player's speed is set.</summary>
    public static double MsPerTick(Score sc) => 60000.0 / Math.Max(20, sc.Tempo) / Dur.Divisions;

    /// <summary>
    /// When the written moment (bar, tick inside it) is first heard, in ms from the start of playing at
    /// <paramref name="fromMeasure"/>, with fermatas and «rit.» as the player plays them; null = that bar is not played.
    /// </summary>
    public static Func<int, double, double?> MomentOf(Score sc, int fromMeasure)
    {
        Build(sc, fromMeasure, out var bars);
        double msPerTick = MsPerTick(sc);
        var first = new Dictionary<int, PlayedBar>();
        foreach (var b in bars) first.TryAdd(b.Measure, b);
        return (m, tick) => first.TryGetValue(m, out var b) ? (b.Start + b.Warp.Forward(tick)) * msPerTick : null;
    }

    public void Stop()
    {
        var c = _cts;
        if (c == null) return;
        c.Cancel();
        _cts = null;
    }

    /// <summary>
    /// Every key of the score from <paramref name="fromMeasure"/>, in time order (key up before key down at the same tick),
    /// with repeats and voltas played as written and fermatas held. A key already down on a staff (two voices in unison)
    /// is not pressed again and goes up only when the last voice holding it lets go.
    /// </summary>
    public static List<ScoreKey> Timeline(Score sc, int fromMeasure, out List<(long Tick, int Measure)> measureStarts)
    {
        var keys = Build(sc, fromMeasure, out var bars);
        measureStarts = bars.Select(b => (b.Start, b.Measure)).ToList();
        return keys;
    }

    /// <summary>
    /// The bars in the order they are played from <paramref name="fromMeasure"/>: a section between |: and :| twice (from
    /// the start of the piece when no |: comes before, as MuseScore), the bars of a volta only on the pass of their number.
    /// </summary>
    public static List<int> PlayOrder(Score sc, int fromMeasure)
    {
        var order = new List<int>();
        int count = sc.Measures.Count;
        if (count == 0) return order;
        int from = Math.Clamp(fromMeasure, 0, count - 1);
        // the section a :| goes back to: the last |: before the bar played from, else the start of the piece
        int sectionStart = 0;
        for (int i = from; i >= 0; i--) if (sc.Measures[i].RepeatStart) { sectionStart = i; break; }
        int pass = sc.Measures[from].Ending ?? 1;
        var taken = new HashSet<int>();
        bool jumped = false, inEnding = false, afterJump = false;
        int limit = 8 * count + 64;
        for (int m = from; m < count && order.Count < limit; )
        {
            var bar = sc.Measures[m];
            // after D.C./D.S. the repeats are not taken again and only the last volta of each group is played (as MuseScore)
            if (afterJump)
            {
                if (bar.Ending is int last && last != LastVolta(sc, m)) { m++; continue; }
                order.Add(m);
                if (bar.Fine) break;
                if (bar.ToCoda && Enumerable.Range(m + 1, count - m - 1).FirstOrDefault(i => sc.Measures[i].Coda, -1) is int coda and >= 0)
                { m = coda; continue; }
                m++;
                continue;
            }
            if (bar.RepeatStart && !jumped && m != sectionStart) { sectionStart = m; pass = 1; }
            jumped = false;
            if (bar.Ending is int n)
            {
                if (n != pass) { m++; continue; }   // a volta of another pass
                inEnding = true;
            }
            else if (inEnding)
            {
                // past the last volta: what follows is a new section
                inEnding = false;
                sectionStart = m; pass = 1;
            }
            order.Add(m);
            if (bar.Barline == BarlineType.RepeatEnd && taken.Add(m))
            {
                pass++;
                m = sectionStart;
                jumped = true;
                inEnding = false;
                continue;
            }
            if (bar.Barline == BarlineType.RepeatEnd && bar.Ending == null)
            {
                // the repeat done: a later :| without a |: goes back to the bar after this one
                sectionStart = m + 1; pass = 1;
            }
            if (bar.Jump != JumpType.None)
            {
                afterJump = true;
                m = bar.Jump == JumpType.DalSegno ? Math.Max(0, sc.Measures.FindIndex(x => x.Segno)) : 0;
                continue;
            }
            // a coda reached without jumping back is not played: the piece ends before it (written after the D.C.)
            if (m + 1 < count && sc.Measures[m + 1].Coda && sc.Measures.Take(m + 1).Any(x => x.ToCoda)) break;
            m++;
        }
        return order;
    }

    /// <summary>The highest volta number of the group of voltas bar <paramref name="m"/> belongs to.</summary>
    private static int LastVolta(Score sc, int m)
    {
        int a = m, b = m;
        while (a > 0 && sc.Measures[a - 1].Ending != null) a--;
        while (b + 1 < sc.Measures.Count && sc.Measures[b + 1].Ending != null) b++;
        return Enumerable.Range(a, b - a + 1).Max(i => sc.Measures[i].Ending ?? 0);
    }

    /// <summary>
    /// «rit.» and «a tempo» (4 Dec 2026, from MuseScore): the words written over the staff are read by the player. From a
    /// «rit.» (rit., ritard., rall., allarg.) every quarter is a little slower than the one before, down to about two thirds
    /// of the speed; «a tempo» (or «Tempo I») goes back to the speed of the piece. A jump back (repeat, D.C.) starts in time.
    /// </summary>
    public sealed class TempoState
    {
        /// <summary>How much slower each quarter of a rit. is than the one before, and the slowest it gets.</summary>
        public const double RitPerQuarter = 0.07, RitMost = 1.55;
        public const int Step = 60;

        public double Stretch { get; private set; } = 1;
        public bool Slowing { get; private set; }

        /// <summary>true = the words start a rit., false = «a tempo», null = other words.</summary>
        public static bool? Mark(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            string t = text.Trim().ToLowerInvariant();
            if (t.StartsWith("a tempo") || t.StartsWith("tempo i") || t.StartsWith("tempo primo")) return false;
            if (t.StartsWith("rit") || t.StartsWith("rall") || t.StartsWith("allarg") || t.StartsWith("poco rit") || t.StartsWith("molto rit")) return true;
            return null;
        }

        public void Apply(bool rit)
        {
            Slowing = rit;
            if (!rit) Stretch = 1;
        }

        public void Advance(int ticks)
        {
            if (Slowing) Stretch = Math.Min(RitMost, Stretch * Math.Pow(1 + RitPerQuarter, ticks / (double)Dur.Divisions));
        }

        public void Reset() { Stretch = 1; Slowing = false; }
    }

    /// <summary>A bar as played: where it starts and how its written ticks map to played ones (fermatas).</summary>
    private sealed record PlayedBar(long Start, int Measure, Warp Warp);

    /// <summary>One sounding note (or grace) before ties are joined and unisons merged.</summary>
    private sealed class Sounding
    {
        public long EventStart, Onset, End;
        public int Staff, Voice, Midi, Measure;
        public bool Tie, Grace, Joined;
    }

    private static List<ScoreKey> Build(Score sc, int fromMeasure, out List<PlayedBar> bars)
    {
        bars = new();
        var notes = new List<Sounding>();
        long offset = 0;
        var tempo = new TempoState();
        int previous = -1;
        foreach (int m in PlayOrder(sc, fromMeasure))
        {
            int len = sc.LengthOf(m);
            if (m != previous + 1) tempo.Reset();   // a jump back starts again in time
            previous = m;
            var warp = Warp.Of(sc.Measures[m], len, tempo);
            bars.Add(new PlayedBar(offset, m, warp));
            for (int s = 0; s < sc.Staves.Count; s++)
                for (int v = 0; v < StaffMeasure.VoiceCount; v++)
                {
                    int t = 0;
                    foreach (var e in sc.Measures[m].Staves[s].Voice(v))
                    {
                        if (!e.IsRest) AddEvent(notes, e, t, offset, warp, s, v, m);
                        t += e.Ticks;
                    }
                }
            offset += (long)Math.Round(warp.Forward(len));
        }
        JoinTies(notes);
        return Keys(notes);
    }

    private static void AddEvent(List<Sounding> notes, MusicEvent e, int t, long offset, Warp warp, int s, int v, int m)
    {
        long At(double written) => offset + (long)Math.Round(warp.Forward(written));
        int onset = t;
        int graces = e.Graces.Count(g => !g.IsRest);
        if (graces > 0)
        {
            // an acciaccatura (slashed) is quick, on the beat; an appoggiatura takes half the main note
            bool appoggiatura = e.Graces.Any(g => !g.IsRest && !g.Slash);
            int each = appoggiatura ? e.Ticks / 2 / graces : Math.Min(60, e.Ticks / (2 * graces));
            if (each > 0)
            {
                int i = 0;
                foreach (var g in e.Graces.Where(g => !g.IsRest))
                {
                    foreach (var gn in g.Notes)
                        notes.Add(new Sounding
                        {
                            EventStart = At(t + i * each), Onset = At(t + i * each), End = At(t + (i + 1) * each) + 2,
                            Staff = s, Voice = v, Midi = Math.Clamp(gn.Pitch.Midi, 0, 127), Measure = m, Grace = true,
                        });
                    i++;
                }
                onset = t + graces * each;
            }
        }
        // a breath mark: the note lets go a little early (a quarter of its value, at most an eighth), not when tied on
        int breath = e.Breath ? Math.Min(e.Ticks / 4, Dur.Divisions / 2) : 0;
        foreach (var n in e.Notes)
            notes.Add(new Sounding
            {
                EventStart = At(t), Onset = At(onset), End = At(t + e.Ticks - (n.Tie ? 0 : breath)),
                Staff = s, Voice = v, Midi = Math.Clamp(n.Pitch.Midi, 0, 127), Measure = m, Tie = n.Tie,
            });
    }

    /// <summary>
    /// A tied note goes on through the note of the same pitch on its staff that starts where it ends (in its own voice
    /// first, else in another); with none it ends with its own value.
    /// </summary>
    private static void JoinTies(List<Sounding> notes)
    {
        var byStart = notes.Where(n => !n.Grace).ToLookup(n => (n.Staff, n.Midi, n.EventStart));
        foreach (var n in notes.OrderBy(n => n.EventStart))
        {
            if (n.Joined) continue;
            while (n.Tie)
            {
                var next = byStart[(n.Staff, n.Midi, n.End)].Where(c => !c.Joined && c != n)
                    .OrderBy(c => c.Voice == n.Voice ? 0 : 1).FirstOrDefault();
                n.Tie = false;
                if (next == null) break;
                next.Joined = true;
                n.End = next.End;
                n.Tie = next.Tie;
            }
        }
    }

    /// <summary>
    /// The keys: each note down at its onset and up just before its end; a key already held on the staff by another
    /// voice is neither pressed again nor let go until the last voice holding it ends.
    /// </summary>
    private static List<ScoreKey> Keys(List<Sounding> notes)
    {
        var raw = new List<ScoreKey>();
        foreach (var n in notes)
        {
            if (n.Joined) continue;
            long off = Math.Max(n.Onset + 1, n.End - 5);
            raw.Add(new ScoreKey(n.Onset, true, n.Staff, n.Midi, n.Measure));
            raw.Add(new ScoreKey(off, false, n.Staff, n.Midi, n.Measure));
        }
        var held = new Dictionary<(int, int), int>();
        var list = new List<ScoreKey>();
        foreach (var k in raw.OrderBy(e => e.Tick).ThenBy(e => e.On))
        {
            var id = (k.Staff, k.Midi);
            held.TryGetValue(id, out int c);
            if (k.On) { held[id] = c + 1; if (c == 0) list.Add(k); }
            else if (c > 0) { held[id] = c - 1; if (c == 1) list.Add(k); }
        }
        return list;
    }

    /// <summary>
    /// The written ticks of a bar mapped to played ones: the time under a fermata (that event's value, in every voice)
    /// lasts <see cref="FermataStretch"/> times longer, and everything after it moves on.
    /// </summary>
    private sealed class Warp
    {
        // corners of the mapping: (written, played), both from the start of the bar
        private readonly List<(double W, double P)> _points = [(0, 0)];

        /// <summary>
        /// The bar's warp; <paramref name="tempo"/> carries a «rit.» going on from the bars before (1 = in time, more = slower)
        /// and comes back as it is at the end of the bar.
        /// </summary>
        public static Warp Of(Measure bar, int len, TempoState tempo)
        {
            var spans = new List<(int A, int B)>();
            var marks = new List<(int Tick, bool Rit)>();
            foreach (var sm in bar.Staves)
                for (int v = 0; v < StaffMeasure.VoiceCount; v++)
                {
                    int t = 0;
                    foreach (var e in sm.Voice(v))
                    {
                        if (e.Fermata && e.Ticks > 0) spans.Add((t, t + e.Ticks));
                        if (TempoState.Mark(e.Text) is bool rit) marks.Add((t, rit));
                        t += e.Ticks;
                    }
                }
            var edges = new SortedSet<int> { 0, len };
            foreach (var (a, b) in spans) { edges.Add(Math.Min(a, len)); edges.Add(Math.Min(b, len)); }
            foreach (var (t, _) in marks) edges.Add(Math.Min(t, len));
            // a rit. slows little by little: the bar is cut in small steps wherever it may be on
            if (tempo.Slowing || marks.Any(x => x.Rit))
                for (int t = 0; t < len; t += TempoState.Step) edges.Add(t);
            var w = new Warp();
            double played = 0;
            int prev = 0;
            foreach (int b in edges.Where(x => x > 0))
            {
                foreach (var (_, rit) in marks.Where(x => x.Tick == prev).Distinct()) tempo.Apply(rit);
                double mid = (prev + b) / 2.0;
                double stretch = (spans.Any(s => s.A <= mid && mid < s.B) ? FermataStretch : 1) * tempo.Stretch;
                played += (b - prev) * stretch;
                w._points.Add((b, played));
                tempo.Advance(b - prev);
                prev = b;
            }
            return w;
        }

        public double Forward(double written) => Map(written, p => p.W, p => p.P);
        public double Back(double played) => Map(played, p => p.P, p => p.W);

        private double Map(double x, Func<(double W, double P), double> from, Func<(double W, double P), double> to)
        {
            int i = _points.Count - 1;
            while (i > 0 && from(_points[i]) > x) i--;
            var p = _points[i];
            if (i == _points.Count - 1) return to(p) + (x - from(p));   // after the last fermata: one to one
            var q = _points[i + 1];
            double span = from(q) - from(p);
            return span <= 0 ? to(p) : to(p) + (x - from(p)) * (to(q) - to(p)) / span;
        }
    }
}
