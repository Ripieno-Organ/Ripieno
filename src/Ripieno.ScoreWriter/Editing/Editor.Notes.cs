using Ripieno.ScoreWriter.Model;

namespace Ripieno.ScoreWriter.Editing;

/// <summary>Comandi su note, durate, alterazioni, legature.</summary>
public sealed partial class Editor
{
    public void ToggleInputMode()
    {
        if (InputMode) { InputMode = false; Notify(); return; }
        InputMode = true;
        // si parte dalla nota selezionata, ma nella voce scelta con i pulsanti Voce 1 / Voce 2
        Cursor = (Selected ?? new EventRef(0, 0, Voice, 0)) with { Voice = Voice };
        Notify();
    }

    public void ExitInput()
    {
        if (InputMode) InputMode = false;
        else { Selected = null; RangeEnd = null; NoteIndex = -1; }
        Notify();
    }

    void StartInputIfNeeded() { if (!InputMode) ToggleInputMode(); }

    /// <summary>Lettera A-G (step 0=Do ... 6=Si). Con <paramref name="addToChord"/> aggiunge sopra la nota piu' acuta.</summary>
    public void EnterStep(int step, bool addToChord)
    {
        if (addToChord)
        {
            if (Selected is not EventRef r || Get(r) is not MusicEvent ev || ev.IsRest) return;
            int d = ev.Notes.Max(n => n.Pitch.Diatonic) + 1;
            while (((d % 7) + 7) % 7 != step) d++;
            AddToChord(r, ev, d);
            return;
        }
        StartInputIfNeeded();
        int last = LastDiatonic(Cursor.Staff);
        int baseOct = (int)Math.Floor(last / 7.0);
        int best = 0, bestDist = int.MaxValue;
        for (int o = baseOct - 1; o <= baseOct + 1; o++)
        {
            int cand = o * 7 + step, dist = Math.Abs(cand - last);
            if (dist < bestDist) { best = cand; bestDist = dist; }
        }
        PlaceDiatonic(best);
    }

    /// <summary>
    /// The note on the orange mark (the line or space chosen with the arrows) added to the chord just written or chosen
    /// (user, 1 Dec 2026: Alt + a number). The chord keeps its value: the number pressed does not change it.
    /// </summary>
    /// <summary>The chord a note would join (the note just written or chosen), null when there is none.</summary>
    public EventRef? ChordPlace => Selected is EventRef r && Get(r) is { IsRest: false } ? r : null;

    /// <summary>
    /// Shift pressed to make a chord (user, 1 Dec 2026: «non fa nulla»): the mark goes a third above the chord's top note, so
    /// Shift + a number adds a note at once (on the chord's own note it added nothing); the arrows move it elsewhere.
    /// </summary>
    public void StartChordMark()
    {
        if (ChordPlace is not EventRef r || Get(r) is not MusicEvent ev || ev.Notes.Count == 0) return;
        _lastDiatonic[r.Staff] = ev.Notes.Max(n => n.Pitch.Diatonic) + 2;
    }

    /// <summary>The line or space of the note Shift + a number adds to the chord (just written or chosen), null without a chord.</summary>
    public int? ChordDiatonic => ChordPlace is EventRef r ? LastDiatonic(r.Staff) : null;

    /// <summary>Shift + an arrow: the mark on the chord moves up or down (7 = an octave), the chord's notes stay.</summary>
    public bool MoveChordMark(int steps)
    {
        if (ChordPlace is not EventRef r) return false;
        _lastDiatonic[r.Staff] = Math.Clamp(LastDiatonic(r.Staff) + steps, 0, 60);
        Notify();
        return true;
    }

    /// <summary>
    /// The note on the mark joins the chord: the one just written, or an existing one chosen with a touch (user, 1 Dec 2026:
    /// a re added under the fa and si already written). Works in and out of note input.
    /// </summary>
    public void AddWritePitchToChord()
    {
        if (ChordPlace is not EventRef r || Get(r) is not MusicEvent ev || ChordDiatonic is not int d) return;
        AddToChord(r, ev, d);
    }

    /// <summary>The one way a note joins a chord (Alt + letter, Alt + number): spelled in the key of the bar, heard, undoable.</summary>
    /// <summary>What one hand can play (user, 1 Dec 2026): at most 5 notes in a chord, spread over at most a tenth.</summary>
    public const int ChordMaxNotes = 5, ChordMaxSpan = 9;   // a tenth = an octave and a third = 9 lines/spaces

    /// <summary>Why <paramref name="diatonic"/> cannot join the chord in plain words, null = it can.</summary>
    public string? ChordRefusal(int diatonic)
    {
        if (ChordPlace is not EventRef r || Get(r) is not MusicEvent ev || ev.IsRest) return null;
        if (ev.Notes.Any(n => n.Pitch.Diatonic == diatonic)) return null;
        if (ev.Notes.Count >= ChordMaxNotes) return "Una mano suona al massimo 5 note: per altre note usa un'altra voce o l'altra mano";
        int low = Math.Min(diatonic, ev.Notes.Min(n => n.Pitch.Diatonic)), high = Math.Max(diatonic, ev.Notes.Max(n => n.Pitch.Diatonic));
        return high - low > ChordMaxSpan ? "Una mano arriva al massimo a una decima: per note più lontane usa un'altra voce o l'altra mano" : null;
    }

    /// <summary>A note that would not fit the hand: the reason, for the page to show.</summary>
    public event Action<string>? Refused;

    private (EventRef Ref, int Diatonic)? _lastAddedToChord;

    /// <summary>Shift + Backspace: the note last added to the chord taken away again (the top one when it is not known); true = done.</summary>
    public bool RemoveLastChordNote()
    {
        if (ChordPlace is not EventRef r || Get(r) is not MusicEvent ev || ev.Notes.Count < 2) return false;
        int d = _lastAddedToChord is var (at, dia) && at == r && ev.Notes.Any(n => n.Pitch.Diatonic == dia) ? dia : ev.Notes.Max(n => n.Pitch.Diatonic);
        Checkpoint();
        foreach (var piece in TiedPieces(r, ev)) piece.Notes.RemoveAll(n => n.Pitch.Diatonic == d);
        NoteIndex = -1;
        _lastAddedToChord = null;
        _lastDiatonic[r.Staff] = d;
        Commit();
        return true;
    }

    void AddToChord(EventRef r, MusicEvent ev, int diatonic)
    {
        if (ev.Notes.Any(n => n.Pitch.Diatonic == diatonic)) return;
        if (ChordRefusal(diatonic) is string why) { Refused?.Invoke(why); return; }
        Checkpoint();
        _lastAddedToChord = (r, diatonic);
        int step = ((diatonic % 7) + 7) % 7;
        var p = Pitch.FromDiatonic(diatonic, AlterInForce(r.Measure, r.Staff, r.Tick + 1, diatonic));
        JoinChord(r, ev, p);
        NoteIndex = ev.Notes.FindIndex(n => n.Pitch.Diatonic == diatonic);
        _lastDiatonic[r.Staff] = diatonic;
        Preview?.Invoke(new[] { p.Midi }, r.Staff);
        Commit();
    }

    /// <summary>
    /// The pieces of one chord, in order: a chord written longer than what was left of its bar is cut at the bar lines into
    /// pieces with the same notes, each tied to the next. A chord that is whole is its only piece.
    /// </summary>
    List<MusicEvent> TiedPieces(EventRef r, MusicEvent ev)
    {
        static bool Same(MusicEvent a, MusicEvent b) =>
            !a.IsRest && !b.IsRest && a.Notes.Count == b.Notes.Count && a.Notes.All(n => b.Notes.Any(o => o.Pitch.Midi == n.Pitch.Midi));
        var pieces = new List<MusicEvent> { ev };
        for (var at = r; PrevRef(at) is EventRef p && Get(p) is MusicEvent before && before.Notes.All(n => n.Tie) && Same(before, pieces[0]); at = p)
            pieces.Insert(0, before);
        for (var at = r; pieces[^1].Notes.All(n => n.Tie) && NextRef(at) is EventRef x && Get(x) is MusicEvent after && Same(after, pieces[^1]); at = x)
            pieces.Add(after);
        return pieces;
    }

    /// <summary>
    /// The one place a note joins a chord, from the keys of the computer or of the organ: it joins every piece of the chord,
    /// tied as they are (7 Dec 2026: on a chord cut by the bar line it went into the last piece only).
    /// </summary>
    void JoinChord(EventRef r, MusicEvent ev, Pitch p)
    {
        var pieces = TiedPieces(r, ev);
        for (int i = 0; i < pieces.Count; i++)
        {
            pieces[i].Notes.Add(new Note { Pitch = p, Tie = i < pieces.Count - 1 });
            pieces[i].Notes.Sort((a, b) => a.Pitch.Diatonic.CompareTo(b.Pitch.Diatonic));
        }
    }

    void PlaceDiatonic(int diatonic)
    {
        int m = Math.Min(Cursor.Measure, Score.Measures.Count - 1);
        int tick = Cursor.Measure == m ? Cursor.Tick : 0;
        if (m >= 0 && tick >= Score.LengthOf(m) && m + 1 < Score.Measures.Count) { m++; tick = 0; }
        var p = Pitch.FromDiatonic(diatonic, AlterInForce(m, Cursor.Staff, tick, diatonic));
        _lastDiatonic[Cursor.Staff] = diatonic;
        PlaceAtCursor(new MusicEvent { Type = CurDur, Dots = CurDots, Notes = { new Note { Pitch = p } } });
    }

    /// <summary>
    /// The sharp or flat a note letter takes (user, 5 Dec 2026: «il Fa♯ fallo come MuseScore»): the one of the same note
    /// written before it in the bar on that staff (any voice), otherwise the key's. F♯ written, then F again = F♯.
    /// </summary>
    int AlterInForce(int m, int staff, int tick, int diatonic)
    {
        int step = ((diatonic % 7) + 7) % 7;
        int alter = Pitch.KeyAlter(Score.KeyAt(Math.Max(0, m)), step);
        if (m < 0 || m >= Score.Measures.Count || staff >= Score.Staves.Count) return alter;
        int lastStart = -1;
        var sm = Score.Measures[m].Staves[staff];
        for (int v = 0; v < StaffMeasure.VoiceCount; v++)
        {
            var evs = sm.Voice(v);
            var starts = VoiceOps.Starts(evs);
            for (int i = 0; i < evs.Count && starts[i] < tick; i++)
                foreach (var n in evs[i].Notes)
                    if (n.Pitch.Diatonic == diatonic && starts[i] >= lastStart) { lastStart = starts[i]; alter = n.Pitch.Alter; }
        }
        return alter;
    }

    /// <summary>Click sul rigo in modalita' inserimento.</summary>
    public void PlaceAt(int measure, int staff, int tick, int diatonic)
    {
        if (!InputMode) { InputMode = true; }
        Cursor = new EventRef(measure, staff, Voice, tick);
        PlaceDiatonic(diatonic);
    }

    public void EnterRest()
    {
        if (!InputMode && Selected != null) { Delete(); return; }
        StartInputIfNeeded();
        PlaceAtCursor(MusicEvent.Rest(CurDur, CurDots));
    }

    void PlaceAtCursor(MusicEvent e, bool checkpoint = true)
    {
        if (checkpoint) Checkpoint();
        var c = Cursor;
        EnsureMeasure(c.Measure);
        int len = Score.LengthOf(c.Measure);
        if (c.Tick >= len) { c = c with { Measure = c.Measure + 1, Tick = 0 }; EnsureMeasure(c.Measure); len = Score.LengthOf(c.Measure); }
        EnsureVoice(c.Measure, c.Staff, c.Voice);
        var v = Score.Measures[c.Measure].Staves[c.Staff].Voice(c.Voice);
        int idx = VoiceOps.IndexStartingAt(v, c.Tick);
        int advance;
        if (idx >= 0 && v[idx].Tuplet != null)
        {
            v[idx].Notes = e.Notes;
            advance = v[idx].Ticks;
        }
        else if (e.Ticks > len - c.Tick && e.Tuplet == null)
        {
            // non entra: prosegue nelle battute seguenti con legature (come MuseScore)
            RangeEnd = null; NoteIndex = -1;
            (Cursor, var lastPiece) = PlaceAcrossBarlines(c, e);
            Selected = lastPiece;
            _justWritten = null;   // split over bar lines: no dot to add afterwards
            PlayEvent(e, c.Staff);
            Commit();
            return;
        }
        else
        {
            VoiceOps.Overwrite(v, len, c.Tick, e, Score.MeterOf(c.Measure));
            advance = e.Ticks;
        }
        Selected = c; RangeEnd = null; NoteIndex = -1;
        int nt = c.Tick + advance, nm = c.Measure;
        if (nt >= len) { nt = 0; nm++; EnsureMeasure(nm); }
        Cursor = new EventRef(nm, c.Staff, c.Voice, nt);
        _justWritten = (c, Cursor);
        PlayEvent(e, c.Staff);
        Commit();
    }

    /// <summary>
    /// Scrive un evento piu' lungo dello spazio rimasto, spezzandolo sulle stanghette.
    /// Ritorna la nuova posizione del cursore e l'ultimo pezzo scritto (che resta selezionato).
    /// </summary>
    (EventRef Cursor, EventRef Last) PlaceAcrossBarlines(EventRef c, MusicEvent e)
    {
        int remaining = e.Ticks;
        int m = c.Measure, tick = c.Tick;
        bool first = true;
        var last = c;
        while (remaining > 0)
        {
            EnsureMeasure(m);
            int len = Score.LengthOf(m);
            EnsureVoice(m, c.Staff, c.Voice);
            var v = Score.Measures[m].Staves[c.Staff].Voice(c.Voice);
            int chunk = Math.Min(remaining, len - tick);
            int before = remaining;
            foreach (var (type, dots) in Dur.SplitAt(tick, chunk, Score.MeterOf(m), rest: e.IsRest))
            {
                var piece = e.Clone();
                piece.Type = type; piece.Dots = dots; piece.Tuplet = null; piece.FixedTicks = null;
                if (!first) { piece.Text = null; piece.Dynamic = null; piece.SlurStart = false; piece.Fermata = false; }
                remaining -= piece.Ticks;
                foreach (var n in piece.Notes) n.Tie = remaining > 0 || n.Tie;
                VoiceOps.Overwrite(v, len, tick, piece, Score.MeterOf(m));
                last = new EventRef(m, c.Staff, c.Voice, tick);
                tick += piece.Ticks;
                first = false;
            }
            if (tick >= len) { m++; tick = 0; }
            else if (remaining == before)
            {
                // No value fits what is left (a bar a tuplet left a few ticks short, a rest too small to write): on to the
                // next bar, or stop there, never turn here for ever
                if (tick == 0) break;
                m++; tick = 0;
            }
        }
        EnsureMeasure(m);
        return (new EventRef(m, c.Staff, c.Voice, tick), last);
    }

    public void SetDuration(DurationType d)
    {
        CurDur = d; CurDots = 0;
        if (!InputMode && Selected is EventRef r) ChangeDuration(r, d, 0);
        else Notify();
    }

    /// <summary>
    /// Where the next value number (or letter) will write, to draw the cursor there: the input cursor, the rest chosen, or the
    /// start of the score when nothing is chosen. Null = a note is chosen (a number changes its value instead).
    /// </summary>
    public EventRef? WritePlace =>
        InputMode ? Cursor
        : Selected is EventRef r ? (Get(r) is { IsRest: true } ? r with { Voice = Voice } : null)
        : new EventRef(0, 0, Voice, 0);

    /// <summary>The line or space (diatonic step) where the next number writes its note; null with <see cref="WritePlace"/>.</summary>
    public int? WriteDiatonic => WritePlace is EventRef p ? LastDiatonic(p.Staff) : null;

    /// <summary>The place of the next note moved up or down by <paramref name="steps"/> lines/spaces (7 = an octave) before writing it.</summary>
    public bool MoveWritePitch(int steps)
    {
        if (WritePlace is not EventRef p) return false;
        _lastDiatonic[p.Staff] = Math.Clamp(LastDiatonic(p.Staff) + steps, 0, 60);
        Notify();
        return true;
    }

    /// <summary>
    /// A value number pressed (user, 1 Dec 2026): it WRITES a note of that value at the pitch of the last one (a rest with
    /// <paramref name="asRest"/>), at the cursor, or on the rest chosen. A note chosen keeps its old way: its value changes.
    /// </summary>
    public void EnterValue(DurationType d, bool asRest)
    {
        bool onNote = !InputMode && Selected is EventRef r && Get(r) is MusicEvent ev && !ev.IsRest;
        if (onNote) { SetDuration(d); if (asRest) EnterRest(); return; }
        // A dot switched on before the number dots this one value (user, 2 Dec 2026), then goes off
        bool dotted = CurDots > 0;
        CurDur = d;
        StartInputIfNeeded();
        if (asRest) EnterRest(); else PlaceDiatonic(LastDiatonic(Cursor.Staff));
        if (dotted) { CurDots = 0; Notify(); }
    }

    /// <summary>The note (or rest) just written at the cursor and the cursor after it: what the dot key dots.</summary>
    (EventRef Written, EventRef CursorAfter)? _justWritten;

    /// <summary>
    /// The dot key and button (user, 2 Dec 2026): a note just written becomes dotted (pressed again: plain again); a note
    /// chosen on the score is dotted; otherwise the dot is switched on for the next note.
    /// </summary>
    public void DotKey()
    {
        if (InputMode && _justWritten is var (w, after) && Cursor == after && Get(w) is MusicEvent ev && ev.Tuplet == null)
        {
            ChangeDuration(w, ev.IsMeasureRest ? DurationType.Whole : ev.Type, ev.Dots == 0 ? 1 : 0);
            if (Get(w) is MusicEvent ne)
            {
                int len = Score.LengthOf(w.Measure), nt = w.Tick + ne.Ticks, nm = w.Measure;
                if (nt >= len) { nt = 0; nm++; EnsureMeasure(nm); }
                Cursor = new EventRef(nm, w.Staff, w.Voice, nt);
                _justWritten = (w, Cursor);
                Selected = w;
            }
            Notify();
            return;
        }
        ToggleDot();
    }

    public void ToggleDot()
    {
        if (!InputMode && Selected is EventRef r && Get(r) is MusicEvent ev)
        {
            CurDots = ev.Dots == 0 ? 1 : 0;
            ChangeDuration(r, ev.IsMeasureRest ? DurationType.Whole : ev.Type, CurDots);
            return;
        }
        CurDots = CurDots == 0 ? 1 : 0;
        Notify();
    }

    void ChangeDuration(EventRef r, DurationType type, int dots)
    {
        if (Get(r) is not MusicEvent ev || ev.Tuplet != null) { Notify(); return; }
        if (dots > 0 && type == DurationType.ThirtySecond) { Notify(); return; }
        Checkpoint();
        var v = Score.Measures[r.Measure].Staves[r.Staff].Voice(r.Voice);
        int len = Score.LengthOf(r.Measure);
        var ne = ev.Clone();
        ne.Type = type; ne.Dots = dots; ne.FixedTicks = null; ne.Tuplet = null;
        int room = len - r.Tick;
        if (ne.Ticks > room) { var d = Dur.Decompose(room)[0]; ne.Type = d.Type; ne.Dots = d.Dots; }
        VoiceOps.Overwrite(v, len, r.Tick, ne, Score.MeterOf(r.Measure));
        Commit();
    }

    IEnumerable<(EventRef Ref, Note Note)> SelectedNotes()
    {
        var evs = SelectedEvents();
        foreach (var (r, e) in evs)
        {
            if (evs.Count == 1 && NoteIndex >= 0 && NoteIndex < e.Notes.Count) { yield return (r, e.Notes[NoteIndex]); continue; }
            foreach (var n in e.Notes) yield return (r, n);
        }
    }

    void ChangePitches(Func<Pitch, int, Pitch> f)
    {
        var notes = SelectedNotes().ToList();
        if (notes.Count == 0) return;
        Checkpoint();
        foreach (var (r, n) in notes) n.Pitch = f(n.Pitch, Score.KeyAt(r.Measure));
        foreach (var (r, e) in SelectedEvents()) e.Notes.Sort((a, b) => a.Pitch.Diatonic.CompareTo(b.Pitch.Diatonic));
        if (notes.Count == 1)
        {
            var (r, n) = notes[0];
            _lastDiatonic[r.Staff] = n.Pitch.Diatonic;
            if (Get(r) is MusicEvent ev && NoteIndex >= 0) NoteIndex = ev.Notes.IndexOf(n);
        }
        var first = SelectedEvents().FirstOrDefault();
        if (first.Ev != null) PlayEvent(first.Ev, first.Ref.Staff);
        Commit();
    }

    public void TransposeSemitone(int dir) =>
        ChangePitches((p, key) => Pitch.FromMidi(p.Midi + dir, key, dir > 0));

    public void TransposeOctave(int dir) =>
        ChangePitches((p, key) => p with { Octave = p.Octave + dir });

    public void TransposeDiatonic(int dir) =>
        ChangePitches((p, key) =>
        {
            int d = p.Diatonic + dir, step = ((d % 7) + 7) % 7;
            return Pitch.FromDiatonic(d, Pitch.KeyAlter(key, step));
        });

    public void SetAccidental(int alter) => ChangePitches((p, key) => p with { Alter = alter });

    public void ToggleTie()
    {
        if (Selected is not EventRef r || Get(r) is not MusicEvent ev || ev.IsRest) return;
        // Writing, with the place after still empty (a rest): the tied note is written there. If a note is already there
        // (two existing notes to tie) nothing is overwritten: the tie is toggled as outside note input.
        bool nextIsNote = NextRef(r) is EventRef nx && Get(nx) is { IsRest: false };
        if (InputMode && !nextIsNote)
        {
            Checkpoint();
            foreach (var n in ev.Notes) n.Tie = true;
            var e = new MusicEvent { Type = CurDur, Dots = CurDots, Notes = ev.Notes.Select(n => new Note { Pitch = n.Pitch }).ToList() };
            PlaceAtCursor(e, checkpoint: false);
            return;
        }
        Checkpoint();
        var notes = SelectedNotes().Select(x => x.Note).ToList();
        bool tie = !notes.All(n => n.Tie);
        foreach (var n in notes) n.Tie = tie;
        Commit();
    }

    /// <summary>The note chosen is tied but the note after it has none of its pitches: the tie cannot be drawn (use a slur).</summary>
    public bool TieHasNoTarget()
    {
        if (Selected is not EventRef r || Get(r) is not MusicEvent ev || ev.IsRest || !ev.Notes.Any(n => n.Tie)) return false;
        if (NextRef(r) is not EventRef nx || Get(nx) is not MusicEvent next || next.IsRest) return true;
        return !ev.Notes.Where(n => n.Tie).Any(n => next.Notes.Any(m => m.Pitch.Midi == n.Pitch.Midi));
    }

    public void ToggleSlur()
    {
        if (Selected is not EventRef r || Get(r) is not MusicEvent ev) return;
        var evs = SelectedEvents();
        Checkpoint();
        if (evs.Count <= 1 && ev.SlurStart)
        {
            ev.SlurStart = false;
            for (var c = NextRef(r); c is EventRef cc; c = NextRef(cc))
                if (Get(cc) is MusicEvent e2 && e2.SlurStop) { e2.SlurStop = false; break; }
            Commit();
            return;
        }
        EventRef start = evs.Count > 1 ? evs[0].Ref : r;
        EventRef? end = evs.Count > 1 ? evs[^1].Ref : NextRef(r);
        if (end is not EventRef en || Get(en) is not MusicEvent last) { Notify(); return; }
        Get(start)!.SlurStart = true;
        last.SlurStop = true;
        Commit();
    }

    /// <summary>A triplet (Ctrl+Shift+3): see <see cref="MakeTuplet"/>.</summary>
    public void MakeTriplet() => MakeTuplet(3);

    public void Delete()
    {
        if (Block is { } block) { ClearBlock(block); return; }
        var evs = SelectedEvents();
        if (evs.Count == 0) return;
        // A whole bar chosen (touching the bar): Canc takes away only its last note or rest; «Svuota battuta» empties it all.
        if (evs.Count > 1 && evs[0].Ref.Tick == 0 && evs.All(x => x.Ref.Measure == evs[0].Ref.Measure))
        {
            var v = VoiceList(evs[0].Ref.Measure, evs[0].Ref.Staff, evs[0].Ref.Voice);
            if (v != null && evs.Count == v.Count) evs = [evs[^1]];
        }
        Checkpoint();
        // A rest taken away with rests after it: it joins them (the bar stays full of rests, never wiped as «all rests»)
        if (evs.Count == 1 && evs[0].Ev is { IsRest: true, Tuplet: null })
        {
            var rf = evs[0].Ref;
            var rv = VoiceList(rf.Measure, rf.Staff, rf.Voice);
            int ri = rv == null ? -1 : VoiceOps.IndexStartingAt(rv, rf.Tick);
            if (rv != null && ri >= 0 && rv.Count > 1 && rv.Skip(ri).All(e => e.IsRest && e.Tuplet == null))
            {
                int rest = rv.Skip(ri).Sum(e => e.Ticks);
                rv.RemoveRange(ri, rv.Count - ri);
                rv.AddRange(VoiceOps.RestsFor(rf.Tick, rest, Score.MeterOf(rf.Measure)));
                NoteIndex = -1;
                Commit();
                return;
            }
        }
        if (evs.Count == 1 && NoteIndex >= 0 && evs[0].Ev.Notes.Count > 1)
        {
            evs[0].Ev.Notes.RemoveAt(NoteIndex);
            NoteIndex = -1;
            Commit();
            return;
        }
        foreach (var (r, e) in evs)
        {
            e.Notes.Clear();
            e.SlurStart = e.SlurStop = false;
        }
        // Only the voice edited is tidied: the other voices are other layers and are never touched
        foreach (var g in evs.Select(x => (x.Ref.Measure, x.Ref.Staff, x.Ref.Voice)).Distinct())
            TidyVoice(g.Measure, g.Staff, g.Voice);
        NoteIndex = -1;
        ValidateSelection();
        if (Selected == null && evs.Count > 0 && evs[0].Ref.Voice == 0) Selected = evs[0].Ref with { Tick = 0 };
        Commit();
    }

    public void SetText(string? text)
    {
        if (SelectedEvent is not MusicEvent e) return;
        Checkpoint(); e.Text = string.IsNullOrWhiteSpace(text) ? null : text.Trim(); Commit();
    }

    public void SetDynamic(string? dyn)
    {
        if (SelectedEvent is not MusicEvent e) return;
        Checkpoint(); e.Dynamic = string.IsNullOrWhiteSpace(dyn) ? null : dyn.Trim(); Commit();
    }

    public void ToggleFermata() => ToggleFlag(e => e.Fermata, (e, v) => e.Fermata = v, notesOnly: false);
    public void ToggleStaccato() => ToggleFlag(e => e.Staccato, (e, v) => e.Staccato = v, notesOnly: true);
    public void ToggleAccent() => ToggleFlag(e => e.Accent, (e, v) => e.Accent = v, notesOnly: true);
    /// <summary>The breath mark after the notes chosen (5 Dec 2026, from MuseScore's «Respiri e pause»).</summary>
    public void ToggleBreath() => ToggleFlag(e => e.Breath, (e, v) => e.Breath = v, notesOnly: true);
    public void ToggleTrill() => ToggleFlag(e => e.Trill, (e, v) => e.Trill = v, notesOnly: true);

    /// <summary>Sostituisce gli abbellimenti della nota selezionata (lista vuota = li toglie).</summary>
    public void SetGraces(List<MusicEvent> graces)
    {
        if (SelectedEvent is not MusicEvent e || e.IsRest) return;
        Checkpoint();
        e.Graces = graces;
        if (graces.Count > 0 && Selected is EventRef r) Preview?.Invoke(graces[0].Notes.Select(n => n.Pitch.Midi).ToArray(), r.Staff);
        Commit();
    }

    bool IsTiedContinuation(EventRef r, MusicEvent e)
    {
        if (PrevRef(r) is not EventRef p || Get(p) is not MusicEvent prev) return false;
        return e.Notes.Count > 0 && e.Notes.All(n => prev.Notes.Any(q => q.Tie && q.Pitch.Midi == n.Pitch.Midi));
    }

    /// <summary>Note che ricevono una sillaba, dalla selezione in avanti (salta pause e note legate).</summary>
    IEnumerable<(EventRef Ref, MusicEvent Ev)> LyricTargets()
    {
        if (Selected is not EventRef s) yield break;
        for (EventRef? c = IsLyricTarget(s) ? s : NextLyricTarget(s); c is EventRef r; c = NextLyricTarget(r))
            yield return (r, Get(r)!);
    }

    /// <summary>Testo gia' presente dalla selezione in avanti, nel formato del comando (sillabe "A-ve", "_" = nota senza sillaba).</summary>
    public string LyricsTextFromSelection(int verse)
    {
        var sb = new System.Text.StringBuilder();
        var targets = LyricTargets().ToList();
        int last = targets.FindLastIndex(t => t.Ev.LyricAt(verse).Length > 0);
        for (int i = 0; i <= last; i++)
        {
            var syl = targets[i].Ev.LyricAt(verse);
            bool inWord = sb.Length > 0 && sb[^1] == '-';
            if (syl.Length == 0) sb.Append(inWord ? "_-" : "_ ");
            else sb.Append(syl.EndsWith('-') ? syl : syl + " ");
        }
        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// Distribuisce il testo sulle note dalla selezione in avanti: parole separate da spazi,
    /// sillabe da '-', '_' lascia una nota senza sillaba. Testo vuoto = cancella la strofa da qui in avanti.
    /// </summary>
    /// <summary>
    /// The syllables of a lyrics text, one per note: «A-ve» = «A-», «ve»; «_» = a note without syllable, also inside a
    /// word: «pa-_-ce» = «pa-», a held note, «ce».
    /// </summary>
    public static List<string> Syllables(string text)
    {
        var syllables = new List<string>();
        foreach (var word in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (word == "_") { syllables.Add(""); continue; }
            var parts = word.Split('-', StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
                syllables.Add(parts[i] == "_" ? "" : i < parts.Length - 1 ? parts[i] + "-" : parts[i]);
        }
        return syllables;
    }

    /// <param name="keepRest">The words after the last syllable given stay (a stanza dictated, the refrain written after it);
    /// false = the text given is the whole of it, what is left under the notes after goes.</param>
    public int SetLyricsFromSelection(int verse, string text, bool keepRest = false)
    {
        if (Selected == null) return 0;
        var syllables = Syllables(text);
        Checkpoint();
        int k = 0;
        foreach (var (_, e) in LyricTargets())
        {
            if (k < syllables.Count) e.SetLyric(verse, syllables[k++]);
            else if (!keepRest) e.SetLyric(verse, "");
            else break;
        }
        Commit();
        return k;
    }

    public void ToggleInvisible()
    {
        var rests = SelectedEvents().Select(x => x.Ev).Where(e => e.IsRest).ToList();
        if (rests.Count == 0) return;
        Checkpoint();
        bool value = !rests.All(e => e.Invisible);
        foreach (var e in rests) e.Invisible = value;
        Commit();
    }

    /// <summary>Accende/spegne un segno su tutti gli eventi selezionati.</summary>
    void ToggleFlag(Func<MusicEvent, bool> get, Action<MusicEvent, bool> set, bool notesOnly)
    {
        var evs = SelectedEvents().Select(x => x.Ev).Where(e => !notesOnly || !e.IsRest).ToList();
        if (evs.Count == 0) return;
        Checkpoint();
        bool value = !evs.All(get);
        foreach (var e in evs) set(e, value);
        Commit();
    }
}
