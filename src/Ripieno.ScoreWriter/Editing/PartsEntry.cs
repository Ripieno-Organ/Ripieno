using Ripieno.ScoreWriter.Model;

namespace Ripieno.ScoreWriter.Editing;

/// <summary>
/// Writing «a tempo» several parts at once (1 Dec 2026, user: «si potrebbero accendere le voci, per dire: accendi la 1 e la
/// 2, e scrivi sia il soprano che il contralto insieme, e così via. E volendo anche la pedaliera, la 5»). Parts by index:
/// 0 soprano, 1 contralto, 2 tenore, 3 basso, 4 pedale (<see cref="Pedal"/>). Each part lit has its own note held and its
/// own time: the soprano can move in crome while the contralto holds a minima. The value of every note follows the one
/// rule of <see cref="TimedEntry"/> (the stages, <see cref="TimedEntry.ValueFor"/>).
/// Which part a key belongs to: keys pressed within <see cref="TimedEntry.ChordWindowMs"/> are taken together, highest
/// first, and laid on the parts in their order (soprano above contralto above tenore …) at the least distance from each
/// part's last note; a part still holding takes the new note as legato (its note ends there); more keys than parts make a
/// chord in one part. Pedal keys go to the pedal part when it is lit. A part silent while another one sounds gets rests for
/// that time, so the parts stay together; time when every part is silent (the organist thinking) is not a rest.
/// Dot: the key of the part written last pressed again at once and let go at once, as with one part.
/// </summary>
public sealed class PartsEntry
{
    public const int Pedal = 4;

    /// <summary>Where each part sings when it has no note yet (soprano, contralto, tenore, basso, pedale).</summary>
    private static readonly int[] Centres = [72, 65, 57, 50, 40];

    /// <summary>A part still holding its note is taken a little less willingly than a free one.</summary>
    private const double HeldPenalty = 3;

    /// <summary>A second note in the same part (a chord) costs this much: only when there are more keys than parts.</summary>
    private const double ChordPenalty = 24;

    private sealed class Part
    {
        public int Index;
        public readonly List<int> Midis = [];
        public readonly HashSet<int> Held = [];
        public double Start;
        public bool Holding => Midis.Count > 0;
        public double FreeSince = double.NaN;
        public double SilentAtFree;
        public int LastPitch = -1;
        public TimedValue? Last;
        public bool MaybeDot;
    }

    private readonly TimedEntry _rules;
    private Part[] _parts = [];
    private readonly List<(int Midi, bool Pedal, double Ms)> _group = [];
    private bool _started;
    private int _lastPart = -1;
    private double _lastWritten = double.NegativeInfinity;
    private double _silentTotal, _allSilentSince = double.NaN;

    public PartsEntry(TimedEntry rules) => _rules = rules;

    /// <summary>A value written in part <c>int</c> (staff -1: the page writes it at the part's own place).</summary>
    public event Action<int, TimedValue>? Written;

    /// <summary>The value just written in part <c>int</c> gets a dot.</summary>
    public event Action<int, TimedValue>? Dotted;

    /// <summary>The parts lit, from the soprano down.</summary>
    public IReadOnlyList<int> Parts => _parts.Select(p => p.Index).ToList();

    /// <summary>Something is held (the progress bar runs).</summary>
    public bool Holding => _group.Count > 0 || _parts.Any(p => p.Holding);

    /// <summary>How long the note started last has been held at <paramref name="ms"/>.</summary>
    public double HeldMs(double ms)
    {
        if (_group.Count > 0) return ms - _group[0].Ms;
        var held = _parts.Where(p => p.Holding).ToList();
        return held.Count == 0 ? 0 : ms - held.Max(p => p.Start);
    }

    /// <summary>Begins again with these parts lit; their places in the score are the page's.</summary>
    public void Start(IEnumerable<int> parts)
    {
        _parts = parts.Distinct().Order().Select(i => new Part { Index = i }).ToArray();
        _group.Clear();
        _started = false;
        _lastPart = -1;
        _lastWritten = double.NegativeInfinity;
        _silentTotal = 0;
        _allSilentSince = double.NaN;
    }

    public void KeyDown(int midi, bool pedal, double ms)
    {
        Resolve(ms, force: false);
        if (!_started)
        {
            // The parts start together at the first key: one coming in later starts with a rest
            _started = true;
            foreach (var p in _parts) { p.FreeSince = ms; p.SilentAtFree = 0; }
        }
        _group.Add((midi, pedal, ms));
    }

    public void KeyUp(int midi, double ms)
    {
        Resolve(ms, force: _group.Any(g => g.Midi == midi));
        var p = _parts.FirstOrDefault(x => x.Held.Contains(midi));
        if (p == null || !p.Held.Remove(midi) || p.Held.Count > 0) return;
        if (p.MaybeDot && ms - p.Start <= Math.Min(TimedEntry.DotTapMs, 0.35 * _rules.QuarterMs) && p.Last is { } last)
        {
            p.MaybeDot = false;
            p.Midis.Clear();
            p.Last = last with { Dots = 1 };
            Free(p, ms);
            _lastWritten = double.NegativeInfinity;   // one dot only
            Dotted?.Invoke(p.Index, p.Last);
            return;
        }
        Write(p, ms);
    }

    /// <summary>Time passing (the page calls it a few times a second): keys pressed together are laid on the parts.</summary>
    public void Tick(double ms) => Resolve(ms, force: false);

    /// <summary>«Punto» touched on the screen: the value the part written last has just written gets its dot.</summary>
    public void DotNow()
    {
        if (_group.Count > 0 || _parts.FirstOrDefault(p => p.Index == _lastPart) is not { Holding: false, Last: { Dots: 0 } last } part
            || last.Type == DurationType.ThirtySecond) return;
        part.Last = last with { Dots = 1 };
        _lastWritten = double.NegativeInfinity;
        Dotted?.Invoke(part.Index, part.Last);
    }

    /// <summary>Writes everything held (leaving the mode).</summary>
    public void Flush(double ms)
    {
        Resolve(ms, force: true);
        foreach (var p in _parts.Where(p => p.Holding)) Write(p, ms);
    }

    private double SilentUpTo(double ms) => _silentTotal + (double.IsNaN(_allSilentSince) ? 0 : ms - _allSilentSince);

    private void Resolve(double ms, bool force)
    {
        if (_group.Count == 0 || !force && ms - _group[0].Ms <= TimedEntry.ChordWindowMs) return;
        var keys = _group.ToList();
        _group.Clear();
        double at = keys[0].Ms;
        bool pedalLit = _parts.Any(p => p.Index == Pedal);
        var pedalParts = _parts.Where(p => p.Index == Pedal).ToArray();
        var manualParts = _parts.Where(p => p.Index != Pedal).ToArray();
        if (manualParts.Length == 0) manualParts = pedalParts;
        var toPedal = keys.Where(k => pedalLit && k.Pedal).Select(k => k.Midi).ToList();
        var toManuals = keys.Where(k => !(pedalLit && k.Pedal)).Select(k => k.Midi).ToList();
        if (toPedal.Count > 0) Place(toPedal, pedalParts, at);
        if (toManuals.Count > 0) Place(toManuals, manualParts, at);
    }

    private void Place(List<int> keys, Part[] parts, double at)
    {
        if (parts.Length == 0) return;
        var notes = keys.Distinct().OrderDescending().ToList();
        // The dot: the key of the part written last, pressed again at once
        if (notes.Count == 1 && at - _lastWritten <= TimedEntry.DotGapMs
            && parts.FirstOrDefault(p => p.Index == _lastPart) is { Holding: false, Last: { IsRest: false, Dots: 0 } last } again
            && last.Type != DurationType.ThirtySecond && last.Midis.Contains(notes[0]))
        {
            Begin(again, notes, at, maybeDot: true);
            return;
        }
        foreach (var (part, chord) in Assign(notes, parts)) Begin(part, chord, at, maybeDot: false);
    }

    /// <summary>
    /// The notes (highest first) laid on the parts in their order at the least cost: each note goes to a part at or below
    /// the part of the note above it (the same part = a chord, costly), cost = distance from the part's last note.
    /// </summary>
    private static List<(Part Part, List<int> Notes)> Assign(List<int> notes, Part[] parts)
    {
        int n = notes.Count, k = parts.Length;
        var cost = new double[n, k];
        var from = new int[n, k];
        for (int i = 0; i < n; i++)
            for (int j = 0; j < k; j++)
            {
                double here = Distance(notes[i], parts[j]);
                if (i == 0) { cost[i, j] = here; from[i, j] = -1; continue; }
                cost[i, j] = double.PositiveInfinity;
                for (int q = 0; q <= j; q++)
                {
                    double c = cost[i - 1, q] + (q == j ? ChordPenalty : here);
                    if (c < cost[i, j]) { cost[i, j] = c; from[i, j] = q; }
                }
            }
        int best = 0;
        for (int j = 1; j < k; j++) if (cost[n - 1, j] < cost[n - 1, best]) best = j;
        var chosen = new int[n];
        for (int i = n - 1, j = best; i >= 0; j = from[i, j], i--) chosen[i] = j;
        return Enumerable.Range(0, k).Where(j => chosen.Contains(j))
            .Select(j => (parts[j], Enumerable.Range(0, n).Where(i => chosen[i] == j).Select(i => notes[i]).ToList())).ToList();
    }

    private static double Distance(int note, Part p) =>
        p.Holding ? Math.Abs(note - p.Midis.Max()) + HeldPenalty : Math.Abs(note - (p.LastPitch >= 0 ? p.LastPitch : Centres[p.Index]));

    private void Begin(Part p, List<int> notes, double at, bool maybeDot)
    {
        if (p.Holding) Write(p, at);   // legato: its note ends where the new one starts
        else if (!maybeDot && !double.IsNaN(p.FreeSince))
        {
            // The time this part kept silent while another part sounded is a rest
            double gap = at - p.FreeSince - (SilentUpTo(at) - p.SilentAtFree);
            Rests(p, gap);
        }
        if (!double.IsNaN(_allSilentSince)) { _silentTotal += at - _allSilentSince; _allSilentSince = double.NaN; }
        p.Midis.Clear();
        p.Midis.AddRange(notes);
        p.Held.Clear();
        foreach (int m in notes) p.Held.Add(m);
        p.Start = at;
        p.MaybeDot = maybeDot;
    }

    /// <summary>Rests for <paramref name="gapMs"/>, the longest values first (two bars silent = two semibrevi).</summary>
    private void Rests(Part p, double gapMs)
    {
        double quarters = gapMs / _rules.QuarterMs;
        foreach (var stage in _rules.Stages.Reverse())
            while (quarters >= stage.Quarters * TimedEntry.Reach)
            {
                var rest = new TimedValue(-1, [], stage.Type, 0);
                p.Last = rest;
                Written?.Invoke(p.Index, rest);
                quarters -= stage.Quarters;
            }
    }

    private void Write(Part p, double ms)
    {
        var value = new TimedValue(-1, p.Midis.Order().ToList(), _rules.ValueFor(ms - p.Start), 0);
        p.LastPitch = p.Midis.Max();
        p.Last = value;
        p.Midis.Clear();
        p.Held.Clear();
        p.MaybeDot = false;
        Free(p, ms);
        _lastPart = p.Index;
        _lastWritten = ms;
        Written?.Invoke(p.Index, value);
    }

    private void Free(Part p, double ms)
    {
        if (_parts.All(x => !x.Holding) && double.IsNaN(_allSilentSince)) _allSilentSince = ms;
        p.FreeSince = ms;
        p.SilentAtFree = SilentUpTo(ms);
    }
}
