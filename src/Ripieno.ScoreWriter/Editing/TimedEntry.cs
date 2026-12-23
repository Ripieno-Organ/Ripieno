using Ripieno.ScoreWriter.Model;

namespace Ripieno.ScoreWriter.Editing;

/// <summary>What <see cref="TimedEntry"/> found played: a chord (or a rest when <see cref="Midis"/> is empty) and its value.</summary>
public sealed record TimedValue(int Staff, IReadOnlyList<int> Midis, DurationType Type, int Dots)
{
    public bool IsRest => Midis.Count == 0;
}

/// <summary>One step of the progress bar: a value, and how long the key must be held to reach it.</summary>
public sealed record TimedStage(DurationType Type, double Quarters, double ReachMs);

/// <summary>
/// «Scrivi suonando»: the value of a note comes from how long its key is held. Second version (1 Dec 2026, user: «facciamo
/// scorrere una barra di avanzamento con delle tappe che sono le note colorate … quando lasci la nota che ha raggiunto un
/// obiettivo, diventa quella nota con quella durata»): while a key is held it climbs the stages of the group chosen
/// (group 1 croma → semiminima → minima → semibreve, group 2 biscroma → semicroma); the note becomes the last stage reached
/// when the key is let go, or when the next note starts first (legato). A stage is reached a little before its full length
/// (<see cref="Reach"/>), so a note held for its value is never taken for the shorter one.
/// Dot: the same key pressed again quickly and let go at once, right after a note is written («ripremere il pulsante
/// velocemente per dire punto»). Rest: the rest key held climbs the stages like a note; a rest key that sends no release
/// (a piston's program change) gives a rest lasting until the next key. Keys pressed within <see cref="ChordWindowMs"/>
/// of each other are one chord. Every time is told in milliseconds by the caller; no clock inside, so it can be tested.
/// </summary>
public sealed class TimedEntry
{
    /// <summary>Keys pressed within this time of the first one belong to its chord.</summary>
    public const double ChordWindowMs = 70;

    /// <summary>A stage is reached at this share of its length (a quarter held for 0.8 of a beat is a quarter).</summary>
    public const double Reach = 0.8;

    /// <summary>The dot: the key pressed again within this time of the release of the note…</summary>
    public const double DotGapMs = 300;

    /// <summary>…and let go within this time (and within <see cref="DotTapBeats"/> of a beat): a tap, not a new note.</summary>
    public const double DotTapMs = 200;

    private const double DotTapBeats = 0.35;

    private static readonly (DurationType Type, double Quarters)[] Long =
        [(DurationType.Eighth, 0.5), (DurationType.Quarter, 1), (DurationType.Half, 2), (DurationType.Whole, 4)];

    private static readonly (DurationType Type, double Quarters)[] Short =
        [(DurationType.ThirtySecond, 0.125), (DurationType.Sixteenth, 0.25)];

    private sealed class Pending
    {
        public int Staff;
        public readonly List<int> Midis = [];
        public readonly HashSet<int> Held = [];
        public double Start;
        public bool Rest;
        /// <summary>A rest key that sends no release: the rest lasts until the next key.</summary>
        public bool Open;
        /// <summary>The key of the note just written pressed again quickly: a dot if it is let go at once.</summary>
        public bool MaybeDot;
    }

    private Pending? _pending;
    private TimedValue? _last;
    private double _lastWritten = double.NegativeInfinity;

    /// <summary>Quarter notes per minute: the score's tempo, the metronome's beat.</summary>
    public double Bpm { get; set; } = 80;

    /// <summary>False = group 1 (croma … semibreve), true = group 2 (biscroma, semicroma).</summary>
    public bool ShortValues { get; set; }

    /// <summary>A value is ready to be written.</summary>
    public event Action<TimedValue>? Written;

    /// <summary>The value just written gets a dot.</summary>
    public event Action<TimedValue>? Dotted;

    private double MsPerQuarter => 60000.0 / Math.Max(20, Bpm);

    /// <summary>The stages of the group chosen, from the shortest; the first is reached at once.</summary>
    public IReadOnlyList<TimedStage> Stages =>
        (ShortValues ? Short : Long).Select((v, i) => new TimedStage(v.Type, v.Quarters, i == 0 ? 0 : v.Quarters * Reach * MsPerQuarter)).ToList();

    /// <summary>A note or rest is being held (the progress bar runs).</summary>
    public bool Holding => _pending is { } p && (p.Held.Count > 0 || p.Open || p.Rest);

    /// <summary>What is held is a rest.</summary>
    public bool HoldingRest => _pending is { Rest: true };

    /// <summary>Milliseconds held so far at <paramref name="ms"/> (0 when nothing is held).</summary>
    public double HeldMs(double ms) => Holding ? Math.Max(0, ms - _pending!.Start) : 0;

    /// <summary>Milliseconds of one quarter at <see cref="Bpm"/>.</summary>
    public double QuarterMs => MsPerQuarter;

    /// <summary>The value of a note held <paramref name="heldMs"/> (the one rule, used by <see cref="PartsEntry"/> too).</summary>
    public DurationType ValueFor(double heldMs) => Stages[StageAt(heldMs)].Type;

    /// <summary>The index of the last stage reached after <paramref name="heldMs"/>.</summary>
    public int StageAt(double heldMs)
    {
        var stages = Stages;
        int i = 0;
        while (i + 1 < stages.Count && heldMs >= stages[i + 1].ReachMs) i++;
        return i;
    }

    public void KeyDown(int midi, int staff, double ms)
    {
        if (_pending is { Rest: false } chord && chord.Staff == staff && ms - chord.Start <= ChordWindowMs)
        {
            if (!chord.Midis.Contains(midi)) chord.Midis.Add(midi);
            chord.Held.Add(midi);
            return;
        }
        Close(ms);
        bool maybeDot = _last is { IsRest: false } last && last.Dots == 0 && last.Type != DurationType.ThirtySecond
            && last.Midis.Contains(midi) && ms - _lastWritten <= DotGapMs;
        _pending = new Pending { Staff = staff, Start = ms, Midis = { midi }, Held = { midi }, MaybeDot = maybeDot };
    }

    public void KeyUp(int midi, double ms)
    {
        if (_pending is not { Rest: false } p || !p.Held.Remove(midi) || p.Held.Count > 0) return;
        if (p.MaybeDot && ms - p.Start <= Math.Min(DotTapMs, DotTapBeats * MsPerQuarter))
        {
            _pending = null;
            var dotted = _last! with { Dots = 1 };
            _last = dotted;
            _lastWritten = double.NegativeInfinity;   // one dot only
            Dotted?.Invoke(dotted);
            return;
        }
        Write(p, ms - p.Start, ms);
    }

    /// <summary>The rest key went down. <paramref name="releases"/> = it will tell when it is let go (a key, a controller).</summary>
    public void RestDown(int staff, double ms, bool releases = true)
    {
        if (_pending is { Rest: true, Open: false }) return;   // the computer key repeating while held
        Close(ms);
        _pending = new Pending { Staff = staff, Start = ms, Rest = true, Open = !releases };
    }

    /// <summary>The rest key was let go: the rest is written with the stage reached.</summary>
    public void RestUp(double ms)
    {
        if (_pending is { Rest: true, Open: false } p) Write(p, ms - p.Start, ms);
    }

    /// <summary>«Punto» touched on the screen: the value just written (a note or a rest) gets its dot, when nothing is held.</summary>
    public void DotNow()
    {
        if (_pending != null || _last is not { Dots: 0 } last || last.Type == DurationType.ThirtySecond) return;
        _last = last with { Dots = 1 };
        _lastWritten = double.NegativeInfinity;
        Dotted?.Invoke(_last);
    }

    /// <summary>Writes what is held (leaving the mode): as held so far.</summary>
    public void Flush(double ms)
    {
        if (_pending is { } p) Write(p, ms - p.Start, ms);
    }

    /// <summary>Something new starts at <paramref name="ms"/> while a note is still held (legato): it ends here.</summary>
    private void Close(double ms)
    {
        if (_pending is { } p) Write(p, ms - p.Start, ms);
    }

    private void Write(Pending p, double heldMs, double ms)
    {
        _pending = null;
        var stage = Stages[StageAt(heldMs)];
        var value = new TimedValue(p.Staff, p.Rest ? [] : p.Midis.Order().ToList(), stage.Type, 0);
        _last = value;
        _lastWritten = ms;
        Written?.Invoke(value);
    }
}
