using Ripieno.ScoreWriter.Model;

namespace Ripieno.ScoreWriter.Editing;

/// <summary>Navigazione, selezione, battute, armatura, metro.</summary>
public sealed partial class Editor
{
    public void Select(EventRef r, int noteIndex, bool extend)
    {
        if (extend && Selected is EventRef s && s.Staff == r.Staff && s.Voice == r.Voice)
        {
            RangeEnd = r; NoteIndex = -1;
        }
        else if (extend && Selected is EventRef)
        {
            SelectBlock(r);   // another staff or voice: a block of whole bars over the staves between
        }
        else
        {
            _block = null;
            Selected = r; RangeEnd = null; NoteIndex = noteIndex;
            if (Get(r) is MusicEvent e && !e.IsRest)
            {
                if (noteIndex >= 0 && noteIndex < e.Notes.Count) _lastDiatonic[r.Staff] = e.Notes[noteIndex].Pitch.Diatonic;
                PlayEvent(e, r.Staff);
            }
        }
        if (InputMode) { Cursor = r; Voice = r.Voice; }
        Notify();
    }

    /// <summary>Every voice of a bar fitted to its length (voice 1 always there, the others only when written).</summary>
    static void FitVoices(StaffMeasure sm, int len, Meter? meter = null)
    {
        VoiceOps.Fit(sm.V1, len, true, meter);
        for (int v = 1; v < StaffMeasure.VoiceCount; v++)
            if (sm.Voice(v).Count > 0) VoiceOps.Fit(sm.Voice(v), len, false, meter);
    }

    public void SetVoice(int v)
    {
        Voice = Math.Clamp(v, 0, StaffMeasure.VoiceCount - 1);
        v = Voice;
        if (InputMode) Cursor = Cursor with { Voice = v, Tick = Cursor.Tick };
        Notify();
    }

    public void Move(int dir, bool byMeasure, bool extend)
    {
        if (InputMode) { MoveCursor(dir, byMeasure); return; }
        var anchor = extend ? (RangeEnd ?? Selected) : Selected;
        if (anchor is not EventRef r) { Selected = new EventRef(0, 0, 0, 0); Notify(); return; }
        EventRef? target;
        if (byMeasure)
        {
            int m = Math.Clamp(r.Measure + dir, 0, Score.Measures.Count - 1);
            target = Score.Measures[m].Staves[r.Staff].Voice(r.Voice).Count > 0 ? r with { Measure = m, Tick = 0 } : r with { Measure = m, Voice = 0, Tick = 0 };
        }
        else target = dir > 0 ? NextRef(r) : PrevRef(r);
        if (target is not EventRef t) return;
        if (extend) { if (Selected == null) Selected = r; RangeEnd = t; NoteIndex = -1; Notify(); }
        else Select(t, -1, false);
    }

    void MoveCursor(int dir, bool byMeasure)
    {
        var c = Cursor;
        if (byMeasure)
        {
            int m = Math.Clamp(c.Measure + dir, 0, Score.Measures.Count - 1);
            Cursor = c with { Measure = m, Tick = 0 };
        }
        else
        {
            var v = VoiceList(c.Measure, c.Staff, c.Voice);
            if (v == null || v.Count == 0) v = VoiceList(c.Measure, c.Staff, 0)!;
            int idx = VoiceOps.IndexContaining(v, c.Tick);
            var starts = VoiceOps.Starts(v);
            if (dir > 0)
            {
                int nt = idx >= 0 ? starts[idx] + v[idx].Ticks : Score.LengthOf(c.Measure);
                if (nt >= Score.LengthOf(c.Measure))
                {
                    if (c.Measure + 1 >= Score.Measures.Count) return;
                    Cursor = c with { Measure = c.Measure + 1, Tick = 0 };
                }
                else Cursor = c with { Tick = nt };
            }
            else
            {
                if (idx >= 0 && c.Tick > starts[idx]) Cursor = c with { Tick = starts[idx] };
                else if (idx > 0) Cursor = c with { Tick = starts[idx - 1] };
                else if (c.Measure > 0)
                {
                    var pv = VoiceList(c.Measure - 1, c.Staff, c.Voice);
                    if (pv == null || pv.Count == 0) pv = VoiceList(c.Measure - 1, c.Staff, 0)!;
                    Cursor = c with { Measure = c.Measure - 1, Tick = VoiceOps.Starts(pv)[^1] };
                }
            }
        }
        Selected = Get(Cursor) != null ? Cursor : Selected;
        NoteIndex = -1; RangeEnd = null;
        Notify();
    }

    public void MoveStaff(int dir)
    {
        if (InputMode)
        {
            int s = Math.Clamp(Cursor.Staff + dir, 0, Score.Staves.Count - 1);
            Cursor = Cursor with { Staff = s };
            Notify();
            return;
        }
        if (Selected is not EventRef r) return;
        int ns = Math.Clamp(r.Staff + dir, 0, Score.Staves.Count - 1);
        var v = Score.Measures[r.Measure].Staves[ns].V1;
        int idx = VoiceOps.IndexContaining(v, r.Tick);
        if (idx < 0) idx = 0;
        Select(new EventRef(r.Measure, ns, 0, VoiceOps.Starts(v)[idx]), -1, false);
    }

    // ---------- battute ----------

    (int From, int To) SelectedMeasureRange()
    {
        int a = Selected?.Measure ?? (InputMode ? Cursor.Measure : Score.Measures.Count - 1);
        int b = RangeEnd?.Measure ?? a;
        return (Math.Min(a, b), Math.Max(a, b));
    }

    /// <summary>The bar a key or time change goes on: while writing it is the bar of the write place (the last note written
    /// is still «Selected», so the change landed on the bar before), otherwise the first bar chosen.</summary>
    int SignatureMeasure() =>
        InputMode && RangeEnd == null ? Math.Clamp(Cursor.Measure, 0, Score.Measures.Count - 1) : SelectedMeasureRange().From;

    public void InsertMeasure()
    {
        Checkpoint();
        int at = Selected?.Measure ?? (InputMode ? Cursor.Measure : Score.Measures.Count);
        // The new bar stands BEFORE the one chosen: when that one changes the metre, the new bar is in the metre before it
        // (the very first bar takes the signature over, below)
        int like = at > 0 && at < Score.Measures.Count && Score.Measures[at].Time != null ? at - 1 : at;
        var nm = Score.NewMeasure(Score.TimeAt(Math.Max(0, like)).MeasureTicks);
        if (at == 0 && Score.Measures.Count > 0)
        {
            var old = Score.Measures[0];
            nm.KeyFifths = old.KeyFifths; nm.Time = old.Time;
            old.KeyFifths = null; old.Time = null;
        }
        Score.Measures.Insert(at, nm);
        ValidateSelection();
        Commit();
    }

    /// <summary>Whether the score has a sung staff (the line <see cref="Score.Voice"/> or a choir voice).</summary>
    public bool HasVoiceStaff => Score.FirstSung >= 0;

    /// <summary>
    /// The sung line added on top of a score written for the organ only (4 Dec 2026, user: «questo è l'organo, si può aggiungere
    /// la voce del canto?»): an empty treble staff named <see cref="Score.Voice"/>, as «Canto e organo» makes it, a part of its
    /// own when saved. Its first bar of the selection is chosen, ready to write. False when it is already there.
    /// </summary>
    public bool AddVoiceStaff() => AddSungStaves([Score.Voice]) > 0;

    /// <summary>The choices of sung staves to add, in the words of the box, and the staves each one makes.</summary>
    public static readonly (string Label, string[] Names)[] SungChoices =
    [
        ("Canto: un rigo con la melodia", [Score.Voice]),
        ("Coro a 4 voci su 4 righi: Soprano, Contralto, Tenore, Basso", [Score.Soprano, Score.Alto, Score.Tenor, Score.Bass]),
        ("Coro a 4 voci su 2 righi: Soprano e Contralto, Tenore e Basso", [Score.SopranoAlto, Score.TenorBass]),
        ("Coro a 2 voci: Soprano, Contralto", [Score.Soprano, Score.Alto]),
        ("Coro a 3 voci: Soprano, Contralto, Basso", [Score.Soprano, Score.Alto, Score.Bass]),
        ("Solo Soprano", [Score.Soprano]),
        ("Solo Contralto", [Score.Alto]),
        ("Solo Tenore", [Score.Tenor]),
        ("Solo Basso", [Score.Bass]),
    ];

    /// <summary>
    /// Sung staves added on top of the organ (4 Dec 2026, user: «volendo vorrei aggiungere le voci del canto, soprano contralto
    /// tenore basso»), each in its clef (<see cref="Score.SungClef"/>) and in the choir's order, each a part of its own when
    /// saved; staves already there are kept. The first one added is chosen, ready to write. Returns how many were added.
    /// </summary>
    public int AddSungStaves(IReadOnlyList<string> names)
    {
        var missing = names.Where(n => Score.StaffNamed(n) < 0).Distinct().ToList();
        if (missing.Count == 0) return 0;
        int measure = Selected?.Measure ?? 0;
        Checkpoint();
        foreach (var s in Score.Staves.Where(s => s.PartName.Length == 0 && !Score.IsSungName(s.Name)))
            s.PartName = Score.PartName.Length > 0 ? Score.PartName : "Organo";
        int Order(string n) => Array.FindIndex(Score.SungNames, x => string.Equals(x, n, StringComparison.OrdinalIgnoreCase));
        foreach (var name in missing.OrderBy(Order))
        {
            // after the sung staves that come before it in the choir, before everything else
            int at = 0;
            while (at < Score.Staves.Count && Score.IsSung(at) && Order(Score.Staves[at].Name.Trim()) < Order(name)) at++;
            Score.InsertStaff(at, new StaffDef { Name = name, PartName = name, Clef = Score.SungClef(name) });
        }
        int firstAdded = Score.StaffNamed(missing.OrderBy(Order).First());
        Selected = null; RangeEnd = null; NoteIndex = -1; InputMode = false;
        Cursor = new EventRef(measure, firstAdded, 0, 0);
        SelectMeasure(measure, firstAdded);
        Commit();
        return missing.Count;
    }

    /// <summary>
    /// Staff <paramref name="s"/> taken away with its music (MuseScore's «Strumenti», remove), undoable; the last staff stays.
    /// </summary>
    public bool RemoveStaff(int s)
    {
        if (Score.Staves.Count < 2 || s < 0 || s >= Score.Staves.Count) return false;
        Checkpoint();
        Score.RemoveStaff(s);
        Selected = null; RangeEnd = null; NoteIndex = -1; InputMode = false;
        Cursor = new EventRef(Math.Min(Cursor.Measure, Score.Measures.Count - 1), Math.Min(s, Score.Staves.Count - 1), 0, 0);
        Commit();
        return true;
    }

    /// <summary>The staff of the selection or of the cursor (what «Togli il rigo» takes away).</summary>
    public int CurrentStaff => (Selected ?? Cursor).Staff;

    public void AppendMeasures(int count)
    {
        Checkpoint();
        for (int i = 0; i < count; i++)
            Score.Measures.Add(Score.NewMeasure(Score.TimeAt(Score.Measures.Count - 1).MeasureTicks));
        Commit();
    }

    /// <summary>
    /// The whole bar <paramref name="measure"/> of staff <paramref name="staff"/> chosen (a touch on an empty place of the
    /// bar, as MuseScore; or «Battuta» on the side bar): its first and last event of the voice in use, or of voice 1.
    /// </summary>
    public void SelectMeasure(int measure, int staff)
    {
        if (VoiceList(measure, staff, 0) == null) return;
        _block = null;
        // The voice chosen is the layer: its empty bar is not the soprano's. Nothing to choose there, so the cursor goes in it to write.
        if (Voice > 0 && VoiceList(measure, staff, Voice) is not { Count: > 0 })
        {
            InputMode = true;
            Cursor = new EventRef(measure, staff, Voice, 0);
            Selected = null; RangeEnd = null; NoteIndex = -1;
            Notify();
            return;
        }
        int voice = Voice;
        var v = VoiceList(measure, staff, voice)!;
        if (v.Count == 0) return;
        if (InputMode) InputMode = false;
        Selected = new EventRef(measure, staff, voice, 0);
        RangeEnd = v.Count > 1 ? new EventRef(measure, staff, voice, VoiceOps.Starts(v)[^1]) : null;
        NoteIndex = -1;
        Notify();
    }

    /// <summary>The bar of the selection (or of the cursor) emptied on its staff: every voice gone, one bar rest left.</summary>
    public void ClearMeasure()
    {
        if (Block is { } block) { ClearBlock(block); return; }
        var r = Selected ?? (InputMode ? Cursor : (EventRef?)null);
        if (r is not EventRef at || VoiceList(at.Measure, at.Staff, 0) == null) return;
        Checkpoint();
        var sm = Score.Measures[at.Measure].Staves[at.Staff];
        // Only the voice in use (user, 1 Dec 2026): with the contralto chosen the soprano is not touched, and the other way round
        int vi = Math.Clamp(Voice, 0, StaffMeasure.VoiceCount - 1);
        if (vi == 0)
        {
            sm.V1.Clear();
            sm.V1.Add(MusicEvent.MeasureRest(Score.LengthOf(at.Measure)));
            Selected = new EventRef(at.Measure, at.Staff, 0, 0);
        }
        else
        {
            sm.Voice(vi).Clear();
            Selected = null;
        }
        RangeEnd = null; NoteIndex = -1;
        if (InputMode) Cursor = new EventRef(at.Measure, at.Staff, Voice, 0);
        Commit();
    }

    /// <summary>
    /// Writing by playing, Canc: the value just written taken away and the cursor put back on its place, so the next
    /// note played takes it (a wrong note is played again at once). Outside note input it is <see cref="Delete"/>.
    /// </summary>
    public void DeleteBack()
    {
        if (!InputMode || Selected is not EventRef r) { Delete(); return; }
        Delete();
        Cursor = r with { Voice = Voice };
        _lastTimed = null;
        Notify();
    }

    public void DeleteMeasures()
    {
        var (from, to) = SelectedMeasureRange();
        if (to - from + 1 >= Score.Measures.Count) return;
        Checkpoint();
        int key = Score.KeyAt(to + 1 < Score.Measures.Count ? to + 1 : from);
        var time = Score.TimeAt(to + 1 < Score.Measures.Count ? to + 1 : from).Clone();
        Score.Measures.RemoveRange(from, to - from + 1);
        if (from == 0)
        {
            Score.Measures[0].KeyFifths ??= key;
            Score.Measures[0].Time ??= time;
        }
        else if (from < Score.Measures.Count)
        {
            // A change of key or metre written on a bar taken away still holds for the bars after it
            if (Score.KeyAt(from) != key) Score.Measures[from].KeyFifths = key;
            var now = Score.TimeAt(from);
            if (now.Beats != time.Beats || now.BeatType != time.BeatType || now.Symbol != time.Symbol) Score.Measures[from].Time = time;
        }
        Selected = null; RangeEnd = null; NoteIndex = -1;
        if (Cursor.Measure >= Score.Measures.Count) Cursor = Cursor with { Measure = Score.Measures.Count - 1, Tick = 0 };
        Commit();
    }

    public void SetKey(int fifths)
    {
        Checkpoint();
        int m = SignatureMeasure();
        Score.Measures[m].KeyFifths = fifths;
        if (m > 0 && Score.KeyAt(m - 1) == fifths) Score.Measures[m].KeyFifths = null;
        Commit();
    }

    public void SetTime(TimeSig ts)
    {
        Checkpoint();
        int m = SignatureMeasure();
        // Same metre as the bar before (4/4 after C too): the change is taken away, as SetKey does
        bool same = m > 0 && Score.TimeAt(m - 1) is var prev && prev.Beats == ts.Beats && prev.BeatType == ts.BeatType;
        Score.Measures[m].Time = same ? null : ts.Clone();
        Score.Measures[m].LengthOverride = null;
        for (int i = m; i < Score.Measures.Count; i++)
        {
            if (i > m && Score.Measures[i].Time != null) break;
            int len = Score.LengthOf(i);
            for (int s = 0; s < Score.Staves.Count; s++)
            {
                var sm = Score.Measures[i].Staves[s];
                FitVoices(sm, len, Score.MeterOf(i));
            }
        }
        ValidateSelection();
        Commit();
    }

    /// <summary>Rende la prima battuta in levare (durata in tick) o la riporta normale (null).</summary>
    public void SetPickup(int? ticks) => SetLength(0, ticks);

    /// <summary>The bar the bar commands act on (the cursor's while writing, else the first one selected).</summary>
    public int ChosenMeasure => SignatureMeasure();

    /// <summary>
    /// «Durata della battuta…» on the chosen bar, as MuseScore's «Durata effettiva» (5 Dec 2026, user: the last bar of a
    /// hymn lasts 2 quarters in a 4/4 piece and the book writes no 2/4): null or a full bar = as the metre says.
    /// </summary>
    public void SetMeasureLength(int? ticks) => SetLength(SignatureMeasure(), ticks);

    private void SetLength(int m, int? ticks)
    {
        Checkpoint();
        var meas = Score.Measures[m];
        // A metre written only to shorten this bar (the last one, or the next bar sets its own again) is no longer needed
        if (ticks != null && m > 0 && meas.Time != null && (m == Score.Measures.Count - 1 || Score.Measures[m + 1].Time != null))
            meas.Time = null;
        meas.LengthOverride = ticks is int t && t < Score.TimeAt(m).MeasureTicks ? t : null;
        int len = Score.LengthOf(m);
        foreach (var sm in meas.Staves) FitVoices(sm, len, Score.MeterOf(m));
        ValidateSelection();
        Commit();
    }

    /// <summary>The bar line at the end of the selection; the same one chosen again takes it away (3 Dec 2026, user: a «fine
    /// ritornello» put by mistake could not be removed).</summary>
    public void SetBarline(BarlineType type)
    {
        Checkpoint();
        var m = Score.Measures[SelectedMeasureRange().To];
        m.Barline = m.Barline == type ? BarlineType.Normal : type;
        Commit();
    }

    /// <summary>Cambio di chiave dalla battuta selezionata, sul rigo selezionato.</summary>
    public void SetClef(ClefType clef)
    {
        var r = InputMode && RangeEnd == null ? Cursor : Selected ?? new EventRef(0, 0, 0, 0);   // while writing: the write place, as the key and time
        Checkpoint();
        var sm = Score.Measures[r.Measure].Staves[r.Staff];
        if (r.Tick > 0)
        {
            // cambio a meta' battuta, davanti alla nota selezionata
            bool same = Score.ClefAtStart(r.Measure, r.Staff) == clef;
            sm.MidClef = same ? null : clef;
            sm.MidClefTick = r.Tick;
        }
        else if (r.Measure == 0) { Score.Staves[r.Staff].Clef = clef; sm.Clef = null; }
        else Score.Measures[r.Measure].Staves[r.Staff].Clef = Score.ClefAt(r.Measure - 1, r.Staff) == clef ? null : clef;
        Commit();
    }

    /// <summary>Assegna una volta (1., 2.) alle battute selezionate; null la toglie.</summary>
    public void SetEnding(int? number)
    {
        var (from, to) = SelectedMeasureRange();
        Checkpoint();
        for (int m = from; m <= to; m++) Score.Measures[m].Ending = number;
        Commit();
    }

    /// <summary>A double bar line at the start of the first bar chosen (the start of a stanza or refrain at the start of a line).</summary>
    public void ToggleDoubleBefore()
    {
        Checkpoint();
        var m = Score.Measures[SelectedMeasureRange().From];
        m.DoubleBefore = !m.DoubleBefore;
        Commit();
    }

    public void ToggleRepeatStart()
    {
        Checkpoint();
        var m = Score.Measures[SelectedMeasureRange().From];
        m.RepeatStart = !m.RepeatStart;
        Commit();
    }

    /// <summary>D.C. or D.S. at the end of the last bar chosen (pressed again: taken away); 5 Dec 2026, from MuseScore.</summary>
    public void SetJump(JumpType jump)
    {
        Checkpoint();
        var m = Score.Measures[SelectedMeasureRange().To];
        m.Jump = m.Jump == jump ? JumpType.None : jump;
        Commit();
    }

    /// <summary>The sign 𝄋 (start of the first bar chosen), where D.S. goes back to; one in the score.</summary>
    public void ToggleSegno() => ToggleBarMark(SelectedMeasureRange().From, m => m.Segno, (m, v) => m.Segno = v, only: true);
    /// <summary>The coda 𝄌 starts with the first bar chosen.</summary>
    public void ToggleCoda() => ToggleBarMark(SelectedMeasureRange().From, m => m.Coda, (m, v) => m.Coda = v, only: true);
    /// <summary>«Fine» at the end of the last bar chosen.</summary>
    public void ToggleFine() => ToggleBarMark(SelectedMeasureRange().To, m => m.Fine, (m, v) => m.Fine = v, only: true);
    /// <summary>«Al Coda» at the end of the last bar chosen: after the jump back, from here to the coda.</summary>
    public void ToggleToCoda() => ToggleBarMark(SelectedMeasureRange().To, m => m.ToCoda, (m, v) => m.ToCoda = v, only: true);

    void ToggleBarMark(int at, Func<Measure, bool> get, Action<Measure, bool> set, bool only)
    {
        Checkpoint();
        bool value = !get(Score.Measures[at]);
        if (value && only) foreach (var m in Score.Measures) set(m, false);
        set(Score.Measures[at], value);
        Commit();
    }

    public void ToggleSystemBreak()
    {
        Checkpoint();
        var m = Score.Measures[SelectedMeasureRange().To];
        m.SystemBreak = !m.SystemBreak;
        Commit();
    }

    /// <summary>Modifica generica (titolo, righi, tempo...) con annulla.</summary>
    public void Apply(Action<Score> change)
    {
        Checkpoint();
        change(Score);
        ValidateSelection();
        Commit();
    }
}
