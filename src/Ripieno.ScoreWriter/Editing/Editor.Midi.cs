using Ripieno.ScoreWriter.Model;

namespace Ripieno.ScoreWriter.Editing;

/// <summary>
/// Notes written from the organ's keyboards (as MuseScore's MIDI note input): in note input mode a key writes a note of
/// the chosen value at the cursor; keys pressed while the first one is still held join it as a chord. The keyboard the
/// key comes from chooses the staff (the page decides which: right hand, left hand, pedal).
/// </summary>
public sealed partial class Editor
{
    /// <summary>The chord being played: written at this place, keys still held.</summary>
    EventRef? _midiChord;
    readonly HashSet<int> _midiHeld = new();

    /// <summary>Set while a key of the organ writes: the organ already sounds it, no preview.</summary>
    public bool FromKeyboard { get; private set; }

    /// <summary>A key pressed on staff <paramref name="staff"/> (-1 = the cursor's staff).</summary>
    public void MidiKeyDown(int midi, int staff)
    {
        if (_midiChord is EventRef chord && _midiHeld.Count > 0 && chord.Staff == StaffOrCursor(staff) && Get(chord) is MusicEvent ev && !ev.IsRest)
        {
            FromKeyboard = true;
            try { AddMidiToChord(chord, ev, midi); }
            finally { FromKeyboard = false; }
        }
        else
        {
            PlayedChord(staff, [midi], CurDur, CurDots);
            _midiChord = Selected;
        }
        _midiHeld.Add(midi);
    }

    public void MidiKeyUp(int midi)
    {
        _midiHeld.Remove(midi);
        if (_midiHeld.Count == 0) _midiChord = null;
    }

    /// <summary>The last value written by <see cref="EnterTimed"/> and the cursor before it (for its dot).</summary>
    (TimedValue Value, EventRef Before)? _lastTimed;
    int _lastTimedDepth;   // the undo steps there were once it was written: any other edit since, and a dot is not its dot

    /// <summary>A chord or rest found by <see cref="TimedEntry"/>, written at the cursor with its own value (staff -1 = the cursor's).</summary>
    public void EnterTimed(TimedValue v)
    {
        var before = Cursor;
        PlayedChord(v.Staff, v.Midis, v.Type, v.Dots);
        _lastTimed = (v, before);
        _lastTimedDepth = _undo.Count;
    }

    /// <summary>
    /// A value of one part written at that part's own place <paramref name="at"/> (staff and voice in it), writing several
    /// parts at once (<see cref="PartsEntry"/>); returns the place after it, where that part goes on.
    /// </summary>
    public EventRef EnterTimedAt(EventRef at, TimedValue v)
    {
        StartInputIfNeeded();
        Voice = Math.Clamp(at.Voice, 0, StaffMeasure.VoiceCount - 1);
        Cursor = at with { Voice = Voice };
        EnterTimed(v with { Staff = at.Staff });
        return Cursor;
    }

    /// <summary>
    /// The value just written by <see cref="EnterTimed"/> written again with <paramref name="dotted"/>'s dot (the key tapped
    /// again at once): its writing is undone and done again dotted, so one Ctrl+Z takes the dotted note away.
    /// </summary>
    public bool DotLastTimed(TimedValue dotted)
    {
        if (_lastTimed is not var (last, before) || !CanUndo || _undo.Count != _lastTimedDepth || last.Midis.Count != dotted.Midis.Count || last.Type != dotted.Type) return false;
        Undo();
        Cursor = before;
        PlayedChord(dotted.Staff, dotted.Midis, dotted.Type, dotted.Dots);
        _lastTimed = (dotted, before);
        _lastTimedDepth = _undo.Count;
        return true;
    }

    /// <summary>The cursor put on a place touched, without writing (writing by playing: the notes come from the organ).</summary>
    public void SetCursorAt(int measure, int staff, int tick)
    {
        StartInputIfNeeded();
        Cursor = new EventRef(measure, staff, Voice, tick);
        Selected = Get(Cursor) != null ? Cursor : null;
        RangeEnd = null; NoteIndex = -1;
        _lastTimed = null;
        Notify();
    }

    int StaffOrCursor(int staff) => staff < 0 || staff >= Score.Staves.Count ? Cursor.Staff : staff;

    /// <summary>
    /// The one way the organ's keys write: the chord <paramref name="midis"/> (none = a rest) of this value at the cursor,
    /// moved to <paramref name="staff"/> first. Spelled in the key of the bar; no preview (the organ already sounds it).
    /// </summary>
    void PlayedChord(int staff, IReadOnlyList<int> midis, DurationType type, int dots)
    {
        staff = StaffOrCursor(staff);
        FromKeyboard = true;
        try
        {
            StartInputIfNeeded();
            if (staff != Cursor.Staff) Cursor = Cursor with { Staff = staff, Voice = Voice };
            int m = Math.Min(Cursor.Measure, Score.Measures.Count - 1);
            var e = midis.Count == 0 ? MusicEvent.Rest(type, dots) : new MusicEvent { Type = type, Dots = dots };
            foreach (int midi in midis) e.Notes.Add(new Note { Pitch = Spell(midi, m) });
            if (e.Notes.Count > 0) _lastDiatonic[staff] = e.Notes[^1].Pitch.Diatonic;
            PlaceAtCursor(e);
        }
        finally { FromKeyboard = false; }
    }

    /// <summary>The notes of <paramref name="from"/> tied to the notes of the same pitch in <paramref name="to"/> (the command keys' tie).</summary>
    public void TieSamePitches(EventRef from, EventRef to)
    {
        if (Get(from) is not MusicEvent a || Get(to) is not MusicEvent b || a.IsRest || b.IsRest) return;
        bool any = false;
        foreach (var n in a.Notes)
            if (b.Notes.Any(m => m.Pitch.Midi == n.Pitch.Midi)) { n.Tie = true; any = true; }
        if (any) Commit();
    }

    void AddMidiToChord(EventRef r, MusicEvent ev, int midi)
    {
        if (ev.Notes.Any(n => n.Pitch.Midi == midi)) return;
        // Joined to the same undo step as the chord's first note: one Ctrl+Z takes the whole chord away
        JoinChord(r, ev, Spell(midi, r.Measure));
        Commit();
    }

    Pitch Spell(int midi, int measure)
    {
        int key = Score.Measures.Count == 0 ? 0 : Score.KeyAt(Math.Max(0, measure));
        return Pitch.InKey(midi, key);
    }
}
