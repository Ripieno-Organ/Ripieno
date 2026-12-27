using Ripieno.ScoreWriter.Model;

namespace Ripieno.ScoreWriter.Editing;

public readonly record struct EventRef(int Measure, int Staff, int Voice, int Tick);

/// <summary>Stato dell'editor: partitura, cursore di inserimento, selezione, annulla/ripeti.</summary>
public sealed partial class Editor
{
    readonly Stack<Score> _undo = new();
    readonly Stack<Score> _redo = new();
    readonly Dictionary<int, int> _lastDiatonic = new();

    public Editor(Score score) { Score = score; }

    public Score Score { get; private set; }
    public string? FilePath { get; set; }
    public bool Dirty { get; set; }

    public bool InputMode { get; private set; }
    public EventRef Cursor { get; private set; }
    public EventRef? Selected { get; private set; }
    public EventRef? RangeEnd { get; private set; }
    public int NoteIndex { get; private set; } = -1;

    public DurationType CurDur { get; private set; } = DurationType.Quarter;
    public int CurDots { get; private set; }
    public int Voice { get; private set; }

    /// <summary>Notifica ogni cambiamento (partitura o stato) per ridisegnare.</summary>
    public event Action? Changed;
    /// <summary>Note da far suonare come anteprima (midi, rigo).</summary>
    public event Action<int[], int>? Preview;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    void Notify() => Changed?.Invoke();
    void Commit() { Dirty = true; Notify(); }

    void Checkpoint()
    {
        _undo.Push(Score.Clone());
        _redo.Clear();
    }

    public void Undo()
    {
        if (_undo.Count == 0) return;
        _redo.Push(Score);
        Score = _undo.Pop();
        _block = null;   // its bars or staves may be gone with the step taken back
        _lastTimed = null;
        ValidateSelection();
        Commit();
    }

    public void Redo()
    {
        if (_redo.Count == 0) return;
        _undo.Push(Score);
        Score = _redo.Pop();
        _block = null;
        _lastTimed = null;
        ValidateSelection();
        Commit();
    }

    public void Load(Score score, string? path)
    {
        Score = score; FilePath = path; Dirty = false;
        _undo.Clear(); _redo.Clear(); _lastDiatonic.Clear(); _block = null; _lastTimed = null;
        InputMode = false; Selected = null; RangeEnd = null; NoteIndex = -1;
        Cursor = new EventRef(0, 0, 0, 0); Voice = 0;
        Notify();
    }

    void ValidateSelection()
    {
        if (Selected is EventRef r && Get(r) == null) { Selected = null; RangeEnd = null; NoteIndex = -1; }
        if (RangeEnd is EventRef e && Get(e) == null) RangeEnd = null;
        if (Cursor.Measure >= Score.Measures.Count || Cursor.Staff >= Score.Staves.Count)
            Cursor = new EventRef(0, 0, Voice, 0);
    }

    // ---------- accesso agli eventi ----------

    public List<MusicEvent>? VoiceList(int m, int s, int v)
    {
        if (m < 0 || m >= Score.Measures.Count || s < 0 || s >= Score.Staves.Count) return null;
        return Score.Measures[m].Staves[s].Voice(v);
    }

    public MusicEvent? Get(EventRef r)
    {
        var v = VoiceList(r.Measure, r.Staff, r.Voice);
        if (v == null) return null;
        int i = VoiceOps.IndexStartingAt(v, r.Tick);
        return i < 0 ? null : v[i];
    }

    public MusicEvent? SelectedEvent => Selected is EventRef r ? Get(r) : null;

    public EventRef? NextRef(EventRef r)
    {
        var v = VoiceList(r.Measure, r.Staff, r.Voice);
        if (v == null) return null;
        int i = VoiceOps.IndexStartingAt(v, r.Tick);
        if (i >= 0 && i + 1 < v.Count) return r with { Tick = r.Tick + v[i].Ticks };
        var nv = VoiceList(r.Measure + 1, r.Staff, r.Voice);
        return nv is { Count: > 0 } ? r with { Measure = r.Measure + 1, Tick = 0 } : null;
    }

    public EventRef? PrevRef(EventRef r)
    {
        var v = VoiceList(r.Measure, r.Staff, r.Voice);
        if (v == null) return null;
        int i = VoiceOps.IndexStartingAt(v, r.Tick);
        if (i > 0) return r with { Tick = r.Tick - v[i - 1].Ticks };
        var pv = VoiceList(r.Measure - 1, r.Staff, r.Voice);
        if (pv is not { Count: > 0 }) return null;
        return r with { Measure = r.Measure - 1, Tick = VoiceOps.Total(pv) - pv[^1].Ticks };
    }

    static int Compare(EventRef a, EventRef b) => a.Measure != b.Measure ? a.Measure.CompareTo(b.Measure) : a.Tick.CompareTo(b.Tick);

    /// <summary>Eventi selezionati: singolo o intervallo sullo stesso rigo e voce.</summary>
    public List<(EventRef Ref, MusicEvent Ev)> SelectedEvents()
    {
        var res = new List<(EventRef, MusicEvent)>();
        if (Selected is not EventRef a) return res;
        var b = RangeEnd ?? a;
        if (Compare(b, a) < 0) (a, b) = (b, a);
        EventRef? cur = a;
        while (cur is EventRef c && Compare(c, b) <= 0)
        {
            if (Get(c) is MusicEvent e) res.Add((c, e));
            cur = NextRef(c);
        }
        return res;
    }

    public IEnumerable<EventRef> SelectionRefs() => Block is { } b ? BlockRefs(b) : SelectedEvents().Select(x => x.Ref);

    int DefaultDiatonic(int staff) => Score.ClefAt(Math.Min(Cursor.Measure, Score.Measures.Count - 1), staff) switch
    {
        ClefType.Bass => 3 * 7 + 1,   // Re3
        ClefType.Alto => 4 * 7,       // Do4
        ClefType.Tenor => 3 * 7 + 5,  // La3
        ClefType.Treble8vb => 3 * 7 + 6,  // Si3
        _ => 4 * 7 + 6,               // Si4
    };

    int LastDiatonic(int staff) => _lastDiatonic.TryGetValue(staff, out var d) ? d : DefaultDiatonic(staff);

    void EnsureMeasure(int m)
    {
        while (Score.Measures.Count <= m)
            Score.Measures.Add(Score.NewMeasure(Score.TimeAt(Score.Measures.Count - 1).MeasureTicks));
    }

    /// <summary>Voice <paramref name="v"/> (2, 3 or 4) made of rests the length of the bar when it is not there yet.</summary>
    void EnsureVoice(int m, int s, int v)
    {
        if (v == 0) return;
        var voice = Score.Measures[m].Staves[s].Voice(v);
        if (voice.Count == 0) voice.AddRange(VoiceOps.RestsFor(Score.LengthOf(m)));
    }

    /// <summary>The voice just edited left with rests only: voices 2-4 are taken away, voice 1 becomes the bar rest.</summary>
    void TidyVoice(int m, int s, int voiceIndex)
    {
        if (voiceIndex == 0) { CollapseIfEmpty(m, s); return; }
        var voice = Score.Measures[m].Staves[s].Voice(voiceIndex);
        if (voice.Count > 0 && VoiceOps.AllRests(voice)) voice.Clear();
    }

    void CollapseIfEmpty(int m, int s)
    {
        var v1 = Score.Measures[m].Staves[s].V1;
        if (v1.Count > 1 && v1.All(e => e.IsRest && e.Tuplet == null && e.Text == null && e.Dynamic == null && !e.Fermata))
        {
            v1.Clear();
            v1.Add(MusicEvent.MeasureRest(Score.LengthOf(m)));
        }
    }

    void PlayEvent(MusicEvent e, int staff)
    {
        if (!e.IsRest) Preview?.Invoke(e.Notes.Select(n => n.Pitch.Midi).ToArray(), staff);
    }

    public int SelectionMeasure => Selected?.Measure ?? (InputMode ? Cursor.Measure : 0);

    public string Describe()
    {
        string mode = InputMode ? L.T("INSERIMENTO NOTE") : L.T("Modifica");
        string pos = "";
        // Outside note input the bar is the selection's, never the cursor left behind by an earlier input (5 Dec 2026:
        // the status bar showed the bar where the writing had stopped); a range shows the bars from one end to the other.
        // In note input the note just written is shown when there is one, else the place where the next goes.
        EventRef? at = Selected ?? (InputMode ? Cursor : null);
        if (at is EventRef r && r.Measure < Score.Measures.Count && r.Staff < Score.Staves.Count)
        {
            string name = Score.ShownName(Score.Staves[r.Staff].Name);
            if (string.IsNullOrEmpty(name)) name = L.F("Rigo {0}", r.Staff + 1);
            int a = r.Measure, b = RangeEnd is EventRef end ? end.Measure : r.Measure;
            if (b < a) (a, b) = (b, a);
            string Bars(int from, int to) => from == to ? L.F("Battuta {0}", Score.MeasureNumber(from)) : L.F("Battute {0}-{1}", Score.MeasureNumber(from), Score.MeasureNumber(to));
            pos = $"{Bars(a, b)} · {name} · {L.F("Voce {0}", r.Voice + 1)}";
            if (Block is { } bk)
                pos = Bars(bk.FromMeasure, bk.ToMeasure) + " · " + L.F("{0} righi insieme", bk.Staves);
        }
        else pos = L.T("Nessuna nota scelta");
        string sel = "";
        if (SelectedEvent is MusicEvent e)
        {
            string what = e.IsRest ? L.T("Pausa") : string.Join(" ", e.Notes.Select(n => n.Pitch.Name()));
            sel = $" · {what} ({Length(e.Type, e.Dots)})";
        }
        string dur = L.F("Durata: {0}", Length(CurDur, CurDots));
        static string Length(DurationType type, int dots) => dots > 0 ? L.F("{0} puntata", Dur.Name(type)) : Dur.Name(type);
        return $"{mode}  |  {pos}{sel}  |  {dur}";
    }
}
