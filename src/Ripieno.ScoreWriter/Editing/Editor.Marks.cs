using Ripieno.ScoreWriter.Model;

namespace Ripieno.ScoreWriter.Editing;

/// <summary>
/// The marks taken from MuseScore on 4 Dec 2026 (user: «perché non tutte?»): hairpins, octave lines, rehearsal marks,
/// fingering, organ pedal marks, the metronome, tuplets other than the triplet, the enharmonic spelling.
/// </summary>
public sealed partial class Editor
{
    /// <summary>
    /// A hairpin over the notes chosen (one note chosen: to the next one); the same hairpin chosen again on its first note is
    /// taken away, another kind replaces it.
    /// </summary>
    public void SetHairpin(WedgeType kind) =>
        ToggleSpan(e => e.Wedge != WedgeType.None, e => e.Wedge == kind, e => e.Wedge = kind, e => e.Wedge = WedgeType.None,
            e => e.WedgeStop, (e, v) => e.WedgeStop = v, toNext: true);

    /// <summary>8va (+1) or 8vb (-1) over the notes chosen (one note chosen: that note alone); again on its first note = taken away.</summary>
    public void ToggleOttava(int dir) =>
        ToggleSpan(e => e.Ottava != 0, e => e.Ottava == Math.Sign(dir), e => e.Ottava = Math.Sign(dir), e => e.Ottava = 0,
            e => e.OttavaStop, (e, v) => e.OttavaStop = v, toNext: false);

    void ToggleSpan(Func<MusicEvent, bool> hasStart, Func<MusicEvent, bool> sameStart, Action<MusicEvent> setStart, Action<MusicEvent> clearStart,
        Func<MusicEvent, bool> isStop, Action<MusicEvent, bool> setStop, bool toNext)
    {
        if (Selected is not EventRef r || Get(r) is not MusicEvent ev) return;
        var evs = SelectedEvents();
        var start = evs.Count > 1 ? evs[0] : (r, ev);
        Checkpoint();
        bool removeOnly = evs.Count <= 1 && sameStart(start.Item2);
        if (hasStart(start.Item2))
        {
            // the span already starting here goes, with its end
            clearStart(start.Item2);
            for (EventRef? c = start.Item1; c is EventRef cc; c = NextRef(cc))
                if (Get(cc) is MusicEvent e2 && isStop(e2)) { setStop(e2, false); break; }
        }
        if (removeOnly) { Commit(); return; }
        EventRef? end = evs.Count > 1 ? evs[^1].Ref : toNext ? NextRef(r) ?? r : r;
        if (end is not EventRef en || Get(en) is not MusicEvent last) { Commit(); return; }
        setStart(start.Item2);
        setStop(last, true);
        Commit();
    }

    /// <summary>The rehearsal mark of the first bar chosen («A», «Rit.»…); empty or null takes it away.</summary>
    public void SetRehearsal(string? text)
    {
        if (Score.Measures.Count == 0) return;
        int m = SelectedMeasureRange().From;
        Checkpoint();
        Score.Measures[m].Rehearsal = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        Commit();
    }

    /// <summary>The letter after the last one used before the bar chosen (A, B, C…), as MuseScore's next rehearsal mark.</summary>
    public string NextRehearsalLetter()
    {
        int m = Score.Measures.Count == 0 ? 0 : SelectedMeasureRange().From;
        for (int i = m - 1; i >= 0; i--)
            if (Score.Measures[i].Rehearsal is { Length: 1 } t && char.IsLetter(t[0]) && t[0] is not ('Z' or 'z'))
                return ((char)(t[0] + 1)).ToString();
        return "A";
    }

    /// <summary>The fingering of the note chosen («1», «2 4»); empty takes it away.</summary>
    public void SetFingering(string? text)
    {
        var evs = SelectedEvents().Select(x => x.Ev).Where(e => !e.IsRest).ToList();
        if (evs.Count == 0) return;
        Checkpoint();
        foreach (var e in evs) e.Fingering = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        Commit();
    }

    /// <summary>A toe or heel mark on the notes chosen; the same mark again takes it away.</summary>
    public void SetPedalMark(PedalMark mark)
    {
        var evs = SelectedEvents().Select(x => x.Ev).Where(e => !e.IsRest).ToList();
        if (evs.Count == 0) return;
        Checkpoint();
        bool off = evs.All(e => e.Pedal == mark);
        foreach (var e in evs) e.Pedal = off ? PedalMark.None : mark;
        Commit();
    }

    /// <summary>The metronome: quarters a minute (in compound time the dotted quarter is shown as two thirds of it).</summary>
    public void SetTempo(int quartersPerMinute)
    {
        Checkpoint();
        Score.Tempo = Math.Clamp(quartersPerMinute, 20, 300);
        Commit();
    }

    /// <summary>
    /// The other spelling of the notes chosen, as J in MuseScore: Do♯ ↔ Re♭, Mi ↔ Fa♭, Si ↔ Do♭… each press goes to the
    /// next spelling of the same key (double sharps and flats only when nothing else is left).
    /// </summary>
    public void Respell() => ChangePitches((p, key) => NextSpelling(p));

    public static Pitch NextSpelling(Pitch p)
    {
        int midi = p.Midi;
        var all = new List<Pitch>();
        for (int s = 0; s < 7; s++)
            for (int a = -2; a <= 2; a++)
            {
                var q = new Pitch(s, a, 0);
                int oct = (midi - (q.Midi - 12)) / 12 - 1;   // the octave giving the same key
                q = q with { Octave = oct };
                if (q.Midi == midi) all.Add(q);
            }
        var order = all.OrderBy(q => Math.Abs(q.Alter)).ThenBy(q => q.Diatonic).ToList();
        int i = order.FindIndex(q => q == p);
        return order.Count == 0 ? p : order[(i + 1) % order.Count];
    }

    /// <summary>
    /// A tuplet in place of the note chosen, or written at the cursor (MuseScore's Ctrl+2…5): 3 = triplet and 5 = quintuplet of
    /// a plain value, 2 = duplet and 4 = quadruplet of a dotted value (6/8, 9/8).
    /// </summary>
    public bool MakeTuplet(int actual)
    {
        if (InputMode)
        {
            var c = Cursor;
            if (TupletShape(actual, CurDur, CurDots) is not (int normal, var type)) { Notify(); return false; }
            Checkpoint();
            EnsureMeasure(c.Measure);
            int len = Score.LengthOf(c.Measure);
            if (c.Tick >= len) { c = c with { Measure = c.Measure + 1, Tick = 0 }; EnsureMeasure(c.Measure); len = Score.LengthOf(c.Measure); Cursor = c; }
            var whole = MusicEvent.Rest(CurDur, CurDots);
            if (whole.Ticks > len - c.Tick) { Notify(); return false; }
            EnsureVoice(c.Measure, c.Staff, c.Voice);
            var v = Score.Measures[c.Measure].Staves[c.Staff].Voice(c.Voice);
            VoiceOps.Overwrite(v, len, c.Tick, whole, Score.MeterOf(c.Measure));
            int idx = VoiceOps.IndexStartingAt(v, c.Tick);
            v.RemoveAt(idx);
            v.InsertRange(idx, TupletOf(whole, actual, normal, type));
            Commit();
            return true;
        }
        if (Selected is not EventRef r || Get(r) is not MusicEvent ev) return false;
        if (ev.Tuplet != null || ev.IsMeasureRest || TupletShape(actual, ev.Type, ev.Dots) is not (int n, var t)) { Notify(); return false; }
        Checkpoint();
        var list = Score.Measures[r.Measure].Staves[r.Staff].Voice(r.Voice);
        int i = list.IndexOf(ev);
        list.RemoveAt(i);
        list.InsertRange(i, TupletOf(ev, actual, n, t));
        Commit();
        return true;
    }

    /// <summary>The normal count and the value of the notes of a tuplet of <paramref name="actual"/> in place of one value; null = not possible.</summary>
    static (int Normal, DurationType Type)? TupletShape(int actual, DurationType type, int dots)
    {
        var (normal, step) = (actual, dots) switch
        {
            (3, 0) => (2, 1),
            (5, 0) => (4, 2),
            (2, 1) => (3, 1),
            (4, 1) => (3, 1),
            _ => (0, 0),
        };
        if (normal == 0 || (int)type + step > (int)DurationType.ThirtySecond) return null;
        return (normal, type + step);
    }

    static List<MusicEvent> TupletOf(MusicEvent ev, int actual, int normal, DurationType type)
    {
        var first = ev.Clone();
        first.Type = type; first.Dots = 0; first.FixedTicks = null; first.Tuplet = new Tuplet { Actual = actual, Normal = normal };
        foreach (var n in first.Notes) n.Tie = false;
        var res = new List<MusicEvent> { first };
        for (int k = 1; k < actual; k++) res.Add(new MusicEvent { Type = type, Tuplet = new Tuplet { Actual = actual, Normal = normal } });
        return res;
    }
}
