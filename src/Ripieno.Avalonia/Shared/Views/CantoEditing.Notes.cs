using System.IO;
using Ripieno.Player.Controls;
using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Score;
using Ripieno.Player.Engine.Score.Omr;
using Ripieno.Player.Services;

namespace Ripieno.Player.Views;

/// <summary>
/// Editing the notes of a canto on its own score (8 Nov 2026, the user: «un editor proprio qua su canti, aggiungere note
/// come in MuseScore»): touch a note, move it by a semitone or an octave, make it a rest, or choose a length and touch an
/// empty place of a staff to write a note there. Every change is written into the music file at once (like the words)
/// and the score is drawn again; the old bytes are kept for «Annulla».
/// </summary>
public sealed partial class CantoEditing
{
    private readonly Stack<byte[]> _undo = new();
    private bool? _musicEditable;

    /// <summary>The note picked: when it sounds in the score and its pitch; null = none.</summary>
    public (double Seconds, int Midi)? Picked { get; private set; }

    /// <summary>The lengths a new note can have, in ticks of a quarter = 480 (their Italian names, see <see cref="LengthName"/>).</summary>
    public static readonly (string Name, int Ticks)[] Lengths = [("Semibreve", 1920), ("Minima", 960), ("Semiminima", 480), ("Croma", 240), ("Semicroma", 120)];

    /// <summary>«Minima» is also a quality level on the loading page (Minimum): the note lengths get their own English names (and from those the Hungarian ones).</summary>
    public static string LengthName(string name) => L.Language == L.Italian ? name : L.T(name switch
    {
        "Semibreve" => "Semibreve", "Minima" => "Minim", "Semiminima" => "Crotchet", "Croma" => "Quaver", "Semicroma" => "Semiquaver",
        _ => name,
    });

    /// <summary>The length chosen for new notes in ticks (0 = none: a touch picks notes) and whether it is dotted.</summary>
    public int AddTicks { get; private set; }
    public bool Dotted { get; private set; }

    /// <summary>Length of the note a touch on an empty place puts, in ticks; 0 = none chosen.</summary>
    public int AddLength => AddTicks <= 0 ? 0 : AddTicks * (Dotted ? 3 : 2) / 2;

    /// <summary>The length (ticks of <see cref="Lengths"/>, 0 = none) and the dot for the next notes written.</summary>
    public void ChooseLength(int ticks, bool dotted)
    {
        if (ticks == AddTicks && dotted == Dotted) return;   // nothing chosen anew: the hint of what is being done stays
        AddTicks = ticks;
        Dotted = dotted;
        if (AddLength > 0) SetNoteHint(L.T("Tocca un punto del rigo: la nota prende il posto di quello che c'è. Tocca una nota per sceglierla."));
        else if (Picked == null) SetNoteHint(L.T("Tocca una nota della partitura."));
    }

    public bool CanUndo => _undo.Count > 0;

    /// <summary>The music can be written into by Ripieno (MusicXML or a canto made of it): notes, words, written introductions.</summary>
    public bool MusicEditable => _musicEditable ??= WordsEditable();

    private bool WordsEditable()
    {
        try { return StanzaWords.CanEdit(Path); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>«Note» switched on (the note tools are shown) or off (nothing stays picked).</summary>
    public void NotesShown(bool on, double? from = null)
    {
        if (!on) { Cursor = null; Unpick(); }
        else if (Picked == null && Cursor == null) { SelectFirst(from ?? 0); if (Picked != null) return; }
        else SetNoteHint(AddLength > 0 ? L.T("Tocca un punto del rigo: la nota prende il posto di quello che c'è. Tocca una nota per sceglierla.") : L.T("Tocca una nota della partitura."));
    }

    public void Unpick()
    {
        Picked = null;
        HideWords();
        Raise(CantoChange.Pick);
    }

    public byte[]? LoadMusicBytes()
    {
        try { return StanzaWords.LoadMusic(Path); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            AudioLoadLog.AppendError("note del canto non lette", ex);
            SetNoteHint(L.F("Non riesco a leggere la partitura: {0}", ex.Message));
            return null;
        }
    }

    /// <summary>A note of the score touched: it is picked, and its words are shown (none chosen).</summary>
    public void NoteTapped(double seconds, int midi)
    {
        var music = LoadMusicBytes();
        if (music == null) return;
        var note = NearestNote(music, seconds, midi);
        if (note == null)
        {
            Unpick();
            SetNoteHint(L.T("Questa nota non si può modificare: non viene dal file della partitura."));
            return;
        }
        Picked = (seconds, midi);
        Cursor = (note.Part, note.Staff, note.Voice, note.Tick);
        NoteHint = AddLength > 0
            ? L.F("{0}: un tasto della tastiera MIDI scrive qui la nota con la durata scelta e va avanti.", NoteName(midi))
            : L.F("{0}: un tasto della tastiera MIDI le cambia altezza, una durata la allunga o accorcia, Canc la fa pausa.", NoteName(midi));
        ShowWordsOf(music, note);
        Raise(CantoChange.Pick | CantoChange.Hint);
    }

    /// <summary>
    /// Where the next note goes (24 Nov 2026, the user: «quando si seleziona … deve darmi la possibilità di fare tutte le
    /// modifiche che voglio, scegliere minima semiminima ok ma poi anche premere nella tastiera midi»): a voice and a tick
    /// of the song. A touch on an empty place or on a note puts it there; a key of the MIDI keyboard writes a note at it and
    /// moves it on by the note's length, as MuseScore's note input does.
    /// </summary>
    public (int Part, int Staff, int Voice, long Tick)? Cursor { get; private set; }

    /// <summary>When the cursor is in the song (for the line on the score); null = none.</summary>
    public double? CursorSeconds => Cursor is { } c ? Song.SecondsAt(c.Tick) : null;

    /// <summary>
    /// A touch on an empty place of a staff: the cursor goes there, in the voice of the staff's nearest note; with a length
    /// chosen the note touched is written at once (a key of the MIDI keyboard can then write the next ones).
    /// </summary>
    public void Placed(PlaceTap tap)
    {
        if (LoadMusicBytes() is not { } music) return;
        var anchor = tap.AnchorMidi < 0 ? null : NearestNote(music, tap.AnchorSeconds, tap.AnchorMidi);
        // A rest touched is the rest of the file, with its own voice and start (19 Dec 2026): the voice of the note beside
        // it was taken before, and the start rounded, so a rest of the second voice or of a triplet was not the one chosen
        if (tap.OnRest && RestOfFile(music, tap, anchor) is { } rest)
        {
            Picked = null;
            HideWords();
            Cursor = (rest.Part, rest.Staff, rest.Voice, rest.Tick);
            SetNoteHint(L.T("Pausa scelta: premi un tasto sulla tastiera MIDI per metterci una nota (con la durata scelta, o lunga quanto la pausa)."));
            Raise(CantoChange.Pick | CantoChange.Hint);
            return;
        }
        if (anchor == null) { SetNoteHint(L.T("Qui non so in che voce scrivere: tocca un rigo che ha già delle note.")); return; }
        // The place in the song, snapped from the start of its bar to the length chosen (an eighth when none is)
        long tick = TickAtSeconds(tap.Seconds);
        int bar = 1;
        while (bar < Bars.Count && Bars.TickAt(bar + 1) <= tick) bar++;
        long start = Bars.TickAt(bar);
        int unit = AddTicks > 0 ? Math.Min(AddTicks, 480) : 240;
        if (tap.OnRest) tick = (long)Math.Round(tick / 30.0) * 30;   // the rest's own start, cleaned of the time's rounding
        else tick = start + (long)Math.Floor((tick - start) / (double)unit + 0.25) * unit;
        Picked = null;
        HideWords();
        Cursor = (anchor.Part, anchor.Staff, anchor.Voice, tick);
        if (tap.OnRest)
        {
            SetNoteHint(L.T("Pausa scelta: premi un tasto sulla tastiera MIDI per metterci una nota (con la durata scelta, o lunga quanto la pausa)."));
            Raise(CantoChange.Pick | CantoChange.Hint);
            return;
        }
        if (AddLength > 0)
        {
            int length = AddLength;
            var changed = MusicXmlEdit.PutNote(music, anchor.Part, anchor.Staff, anchor.Voice, tick, length, "CDEFGAB"[tap.Step].ToString(), tap.Octave);
            if (ReferenceEquals(changed, music)) { SetNoteHint(L.T("Qui la nota non ci sta: esce dalla battuta o dal rigo.")); return; }
            if (!WriteMusic(changed)) return;
            PushUndo(music);
            Cursor = (anchor.Part, anchor.Staff, anchor.Voice, tick + length);
            var made = MusicXmlEdit.Notes(changed).FirstOrDefault(n => n.Part == anchor.Part && n.Staff == anchor.Staff && n.Voice == anchor.Voice && n.Tick == tick && !n.Rest);
            if (made != null)
            {
                Picked = (Song.SecondsAt(tick), made.Midi);
                NoteHint = L.F("{0} scritto: il cursore va avanti, premi il tasto della nota dopo. Frecce su e giù per correggerlo.", NoteName(made.Midi));
            }
            Raise(CantoChange.Pick | CantoChange.Hint);
            return;
        }
        SetNoteHint(L.T("Cursore qui: scegli la durata e premi un tasto sulla tastiera MIDI (o «Pausa»)."));
        Raise(CantoChange.Pick | CantoChange.Hint);
    }

    /// <summary>The rest of the file drawn where the touch fell: on its staff, starting then; of two voices resting together the one of the note beside.</summary>
    private EditNote? RestOfFile(byte[] music, PlaceTap tap, EditNote? anchor) =>
        tap.RestPart < 0 ? null : MusicXmlEdit.Notes(music)
            .Where(n => n.Rest && n.Part == tap.RestPart && n.Staff == tap.RestStaff && Math.Abs(Song.SecondsAt(n.Tick) - tap.Seconds) < 0.004)
            .OrderBy(n => anchor != null && n.Voice == anchor.Voice ? 0 : 1).ThenBy(n => n.Voice)
            .FirstOrDefault();

    /// <summary>
    /// Writes a note (or a rest) of <paramref name="length"/> ticks at the cursor, in the cursor's voice, and moves the cursor
    /// to its end; the note written is picked. Without a length chosen the note fills the value the cursor is on.
    /// </summary>
    private bool Write(byte[] music, int midi, int length, bool rest)
    {
        if (Cursor is not { } c) return false;
        if (length <= 0) length = ValueAt(music, c) is { } v ? v : 480;
        string step = "C"; int octave = 4;
        if (!rest) (step, octave) = (SharpSteps[midi % 12], midi / 12 - 1);
        var changed = MusicXmlEdit.PutNote(music, c.Part, c.Staff, c.Voice, c.Tick, length, step, octave);
        if (ReferenceEquals(changed, music)) { SetNoteHint(L.T("Qui la nota non ci sta: esce dalla battuta. Scegli una durata più corta.")); return false; }
        var made = MusicXmlEdit.Notes(changed).FirstOrDefault(n => n.Part == c.Part && n.Staff == c.Staff && n.Voice == c.Voice && n.Tick == c.Tick && !n.Rest);
        if (made != null)
            changed = rest ? MusicXmlEdit.ToRest(changed, made.Index) : MusicXmlEdit.SetPitch(changed, made.Index, midi);
        if (!WriteMusic(changed)) return false;
        PushUndo(music);
        Cursor = (c.Part, c.Staff, c.Voice, c.Tick + length);
        if (rest) { Picked = null; NoteHint = L.T("Pausa scritta: il cursore va avanti. Premi un tasto per la nota dopo."); }
        else
        {
            Picked = (Song.SecondsAt(c.Tick), midi);
            NoteHint = L.F("{0} scritto: il cursore va avanti, premi il tasto della nota dopo. Frecce su e giù per correggerlo.", NoteName(midi));
        }
        Raise(CantoChange.Pick | CantoChange.Hint);
        return true;
    }

    /// <summary>
    /// The cursor one value back (-1) or on (+1) in its voice, the note there picked (24 Nov 2026, the user: «devi anche
    /// avere la possibilità di ritornare indietro»): a note written wrong is reached again and rewritten with a key.
    /// </summary>
    public void StepCursor(int direction)
    {
        if (Cursor is not { } c || LoadMusicBytes() is not { } music) { SetNoteHint(L.T("Tocca prima una nota o un punto del rigo.")); return; }
        var voice = MusicXmlEdit.Notes(music).Where(n => n.Part == c.Part && n.Staff == c.Staff && n.Voice == c.Voice).ToList();
        var ticks = voice.Select(n => n.Tick).Distinct().Order().ToList();
        long? to = direction < 0 ? ticks.LastOrDefault(t => t < c.Tick, -1) : ticks.FirstOrDefault(t => t > c.Tick, -1);
        if (to is not { } tick || tick < 0) { SetNoteHint(direction < 0 ? L.T("Sei all'inizio di questa voce.") : L.T("Sei alla fine di questa voce.")); return; }
        Cursor = (c.Part, c.Staff, c.Voice, tick);
        var here = voice.Where(n => n.Tick == tick && !n.Rest).OrderByDescending(n => n.Midi).FirstOrDefault();
        HideWords();
        if (here != null)
        {
            Picked = (Song.SecondsAt(tick), here.Midi);
            NoteHint = L.F("{0}: un tasto della tastiera MIDI la riscrive, una durata la cambia, Canc la fa pausa.", NoteName(here.Midi));
        }
        else
        {
            Picked = null;
            NoteHint = L.T("Pausa: un tasto della tastiera MIDI ci mette una nota.");
        }
        Raise(CantoChange.Pick | CantoChange.Hint);
    }

    /// <summary>Ticks from the cursor to the end of the value (note or rest) of its voice that holds it; null = none there.</summary>
    private static int? ValueAt(byte[] music, (int Part, int Staff, int Voice, long Tick) c)
    {
        var notes = MusicXmlEdit.Notes(music);
        // EditNote.Duration is in the bar's divisions: the next value of the voice gives its end on the song's grid
        var voice = notes.Where(n => n.Part == c.Part && n.Staff == c.Staff && n.Voice == c.Voice).GroupBy(n => n.Tick).Select(g => g.Key).OrderBy(t => t).ToList();
        int at = voice.FindLastIndex(t => t <= c.Tick);
        if (at < 0 || at + 1 >= voice.Count) return null;
        return (int)(voice[at + 1] - c.Tick);
    }

    private static readonly string[] SharpSteps = ["C", "C", "D", "D", "E", "F", "F", "G", "G", "A", "A", "B"];

    /// <summary>
    /// A length chosen while a note is picked: the note takes that length (and the dot), at the same place and pitch; what
    /// it no longer covers becomes a rest, what it now covers is gone. False when nothing is picked.
    /// </summary>
    public bool LengthOfPicked(int ticks, bool dotted)
    {
        if (Picked is not { } p || ticks <= 0 || LoadMusicBytes() is not { } music) return false;
        var note = NearestNote(music, p.Seconds, p.Midi);
        if (note == null) return false;
        Cursor = (note.Part, note.Staff, note.Voice, note.Tick);
        int length = ticks * (dotted ? 3 : 2) / 2;
        if (!Write(music, p.Midi, length, rest: false)) return true;
        // The note just changed stays picked and the cursor stays on it: another length can be tried at once
        Cursor = (note.Part, note.Staff, note.Voice, note.Tick);
        NoteHint = L.F("{0}: ora dura {1}. Un tasto della tastiera MIDI la cambia di altezza.", NoteName(p.Midi), LengthWords(length));
        Raise(CantoChange.Pick | CantoChange.Hint);
        return true;
    }

    private static string LengthWords(int ticks) => ticks switch
    {
        1920 => L.T("una semibreve"), 1440 => L.T("una minima puntata"), 960 => L.T("una minima"), 720 => L.T("una semiminima puntata"),
        480 => L.T("una semiminima"), 360 => L.T("una croma puntata"), 240 => L.T("una croma"), 120 => L.T("una semicroma"),
        _ => L.F("{0} tick", ticks),
    };

    /// <summary>The tick of the song that sounds at a time (the clock runs the same way, so a search finds it).</summary>
    private long TickAtSeconds(double seconds)
    {
        long lo = 0, hi = Song.Events.Count == 0 ? 0 : Song.Events.Max(e => e.Tick) + 1920;
        while (lo < hi)
        {
            long mid = (lo + hi) / 2;
            if (Song.SecondsAt(mid) < seconds) lo = mid + 1; else hi = mid;
        }
        return lo;
    }

    /// <summary>
    /// The note of the file a note on the score comes from: the one sounding at that time with that pitch. The score is drawn
    /// from the song, and the song may have been reduced, so the time is matched loosely and the nearest one wins.
    /// </summary>
    private EditNote? NearestNote(byte[] music, double seconds, int midi) =>
        MusicXmlEdit.Notes(music).Where(n => !n.Rest && n.Midi == midi)
            .Select(n => (Note: n, Gap: Math.Abs(Song.SecondsAt(n.Tick) - seconds)))
            .Where(x => x.Gap < 0.25)
            .OrderBy(x => x.Gap)
            .Select(x => x.Note)
            .FirstOrDefault();

    /// <summary>
    /// A key played on the organ's keyboards while a note is picked puts the picked note on that pitch (15 Nov 2026, the
    /// user: «evidenzio una nota e … possa anche premere nella tastiera il suo posto corretto»). Call it on the UI thread.
    /// </summary>
    public void KeyboardNote(int midi)
    {
        if (Asking) return;   // a question is open: a hand resting on the keys writes nothing under it
        // A note picked and no length chosen: the key corrects its pitch. Otherwise the key writes at the cursor.
        if (Picked is { } p && (AddLength <= 0 || Cursor == null))
        {
            if (midi != p.Midi) MovePicked(midi - p.Midi);
            return;
        }
        if (Cursor == null) { SetNoteHint(L.T("Tocca prima il punto del rigo dove scrivere.")); return; }
        if (LoadMusicBytes() is { } music) Write(music, midi, AddLength, rest: false);
    }

    public void MovePicked(int semitones)
    {
        if (Picked is not { } p) return;
        int midi = Math.Clamp(p.Midi + semitones, 12, 120);
        if (midi == p.Midi) return;
        if (Apply((music, note) => MusicXmlEdit.Shift(music, note.Index, semitones)))
        {
            Picked = (p.Seconds, midi);
            NoteHint = L.F("{0}: frecce su e giù per spostarla, Canc per la pausa.", NoteName(midi));
            Raise(CantoChange.Pick | CantoChange.Hint);
        }
    }

    public void RestPicked()
    {
        // No note picked but a cursor: a rest of the length chosen is written there and the cursor moves on
        if (Picked == null)
        {
            if (Cursor != null && LoadMusicBytes() is { } music) Write(music, 60, AddLength, rest: true);
            return;
        }
        if (Apply((music, note) => MusicXmlEdit.ToRest(music, note.Index)))
        {
            Unpick();
            SetNoteHint(L.T("La nota è diventata una pausa. Il cursore resta qui: un tasto della tastiera MIDI la rimette."));
        }
    }

    /// <summary>Runs an edit on the note picked, writes it and draws the score again. False when nothing changed.</summary>
    private bool Apply(Func<byte[], EditNote, byte[]> edit)
    {
        if (Picked is not { } p || LoadMusicBytes() is not { } music) return false;
        var note = NearestNote(music, p.Seconds, p.Midi);
        if (note == null) { Unpick(); SetNoteHint(L.T("Non trovo più la nota.")); return false; }
        byte[] changed = edit(music, note);
        if (ReferenceEquals(changed, music)) return false;
        if (!WriteMusic(changed)) return false;
        PushUndo(music);
        return true;
    }

    /// <summary>The bytes before a change, for «Annulla» (at most 100 steps).</summary>
    public void PushUndo(byte[] music)
    {
        _undo.Push(music);
        if (_undo.Count > 100) { var kept = _undo.Reverse().Skip(_undo.Count - 100).ToArray(); _undo.Clear(); foreach (var b in kept) _undo.Push(b); }
        Raise(CantoChange.Pick);
    }

    /// <summary>The undo steps go (a change that moved the sections, or the kind of the music): one undo would break them.</summary>
    public void ClearUndo()
    {
        _undo.Clear();
        Raise(CantoChange.Pick);
    }

    public void Undo()
    {
        if (_undo.Count == 0) return;
        var old = _undo.Peek();
        if (!WriteMusic(old)) return;
        _undo.Pop();
        Unpick();
        SetNoteHint(L.T("Modifica annullata."));
    }

    /// <summary>
    /// Saves the music into the file and reads it again (the bars stay where they are: a note never changes the bar count;
    /// MuseScore may, so the bars chosen stay inside the score). The music on the stand goes back to the first bar chosen.
    /// </summary>
    public bool WriteMusic(byte[] music, string? extension = null)
    {
        try
        {
            Session.StopHymnNow();
            StanzaWords.SaveMusic(Path, music, extension);
            var song = Prepared(MusicXmlSong.LoadAny(Path), Canto.MusicOnly);
            Song = song;
            Bars = new BarMap(song);
            _planned = null;
            if (From > Bars.Count) SetSelection(0, 0);
            else if (To > Bars.Count) To = Bars.Count;
            Preview(Math.Max(1, From));
            Hint = L.F("Note modificate alle {0:HH:mm} nella partitura.", DateTime.Now);
            Raise(CantoChange.Music | CantoChange.Selection | CantoChange.Hint);
            RefreshDoubts(music);
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            AudioLoadLog.AppendError("note del canto non salvate", ex);
            SetNoteHint(L.F("Non riesco a salvare la modifica: {0}", ex.Message));
            return false;
        }
    }

    /// <summary>
    /// A scanned canto is checked again after every change of its notes: a bar that adds up now loses its «?»
    /// (15 Nov 2026, the user: «fa in modo che possa sistemare il ? e che poi sparisca»).
    /// </summary>
    private void RefreshDoubts(byte[] music)
    {
        if (ScanPath == null && !OmrSidecar.HasDoubts(Path)) return;
        try
        {
            var (bars, doubts) = OmrSidecar.Recheck(Path, music);
            ShowDoubts(bars, doubts);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            AudioLoadLog.AppendError("controllo battute dopo la modifica", ex);
        }
    }

    private void ShowDoubts(IReadOnlyList<int> bars, IReadOnlyList<string> doubts)
    {
        Doubts = doubts;
        DoubtfulBars = bars.ToHashSet();
        Hint = doubts.Count > 0 ? L.F("Da controllare con la pagina (battute col «?»): {0}", string.Join(" ", doubts)) : L.T("Tutte le battute tornano: nessun «?» rimasto.");
        Raise(CantoChange.Doubts | CantoChange.Hint);
    }

    /// <summary>The bars chosen are right as they are (checked against the page): their «?» goes away and stays away.</summary>
    public void AcceptChosenBars()
    {
        if (From <= 0) { SetNoteHint(L.T("Tocca prima la battuta col «?» che hai controllato.")); return; }
        var chosen = Enumerable.Range(From, To - From + 1).Where(DoubtfulBars.Contains).ToList();
        if (chosen.Count == 0) { SetNoteHint(L.T("Nelle battute scelte non c'è nessun «?».")); return; }
        try
        {
            OmrSidecar.SaveAccepted(Path, OmrSidecar.LoadAccepted(Path).Concat(chosen));
            var (bars, doubts) = OmrSidecar.LoadDoubts(Path);
            ShowDoubts(bars, doubts);
            SetNoteHint(L.F("Battuta {0}: segnata come giusta.", string.Join(", ", chosen)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            AudioLoadLog.AppendError("battuta segnata come giusta", ex);
        }
    }

    /// <summary>A key of the computer keyboard for the note picked: up/down a semitone (an octave with Shift), Delete = rest.</summary>
    /// <summary>
    /// The keys of «Note» (24 Nov 2026, the user: «parte con la prima nota … quando vado a destra con le frecce va alla nota
    /// successiva o se vado in basso va a quella sotto e posso cancellare o tornare indietro … deve essere molto
    /// semplificato»): ← → the note before / after in its voice, ↑ ↓ the note above / below sounding at the same time
    /// (chord, then the other staves), Ctrl+↑↓ a semitone (with Shift an octave), Canc = rest, ⌫ = rest and one back.
    /// </summary>
    public bool NoteKey(NoteKeyAction action)
    {
        if (Cursor == null && action != NoteKeyAction.None) { SelectFirst(); if (action is NoteKeyAction.Next or NoteKeyAction.Previous) return true; }
        switch (action)
        {
            case NoteKeyAction.Previous: StepCursor(-1); return true;
            case NoteKeyAction.Next: StepCursor(1); return true;
            case NoteKeyAction.Above: StepVertical(1); return true;
            case NoteKeyAction.Below: StepVertical(-1); return true;
            case NoteKeyAction.SemitoneUp: MovePicked(1); return true;
            case NoteKeyAction.SemitoneDown: MovePicked(-1); return true;
            case NoteKeyAction.OctaveUp: MovePicked(12); return true;
            case NoteKeyAction.OctaveDown: MovePicked(-12); return true;
            case NoteKeyAction.Rest: RestPicked(); return true;
            case NoteKeyAction.Back:
                if (Picked != null) RestPicked();
                StepCursor(-1);
                return true;
            default: return false;
        }
    }

    /// <summary>
    /// «Note» switched on with nothing picked: the first note from <paramref name="from"/> (the place of the score in sight,
    /// where the listening stopped) is picked, the cursor on it (24 Nov 2026, the user: it went back to the start).
    /// </summary>
    public void SelectFirst(double from = 0)
    {
        if (LoadMusicBytes() is not { } music) return;
        var first = MusicXmlEdit.Notes(music).Where(n => !n.Rest && Song.SecondsAt(n.Tick) >= from - 0.01).OrderBy(n => n.Tick).ThenBy(n => n.Part).ThenBy(n => n.Staff).ThenByDescending(n => n.Midi).FirstOrDefault();
        if (first == null) return;
        PickNote(first);
    }

    private void PickNote(EditNote n)
    {
        HideWords();
        Cursor = (n.Part, n.Staff, n.Voice, n.Tick);
        Picked = (Song.SecondsAt(n.Tick), n.Midi);
        NoteHint = L.F("{0}: ← → nota prima/dopo, ↑ ↓ nota sopra/sotto, tasto MIDI la riscrive, Canc pausa, ⌫ indietro.", NoteName(n.Midi));
        Raise(CantoChange.Pick | CantoChange.Hint);
    }

    /// <summary>The note just above (+1) or below (-1) the one picked among those that sound at its time, every staff together.</summary>
    private void StepVertical(int direction)
    {
        if (Cursor is not { } c || LoadMusicBytes() is not { } music) return;
        // Top to bottom as on the page: part by part, staff by staff, high to low
        var together = MusicXmlEdit.Notes(music).Where(n => !n.Rest && n.Tick == c.Tick)
            .OrderBy(n => n.Part).ThenBy(n => n.Staff).ThenByDescending(n => n.Midi).ToList();
        int midi = Picked?.Midi ?? int.MaxValue;
        int at = together.FindIndex(n => n.Part == c.Part && n.Staff == c.Staff && n.Voice == c.Voice && n.Midi == midi);
        if (at < 0) at = together.FindIndex(n => n.Part == c.Part && n.Staff == c.Staff);
        int to = at - direction;
        if (at < 0 || to < 0 || to >= together.Count) { SetNoteHint(direction > 0 ? L.T("Sopra non c'è un'altra nota.") : L.T("Sotto non c'è un'altra nota.")); return; }
        PickNote(together[to]);
    }

    public enum NoteKeyAction { None, Previous, Next, Above, Below, SemitoneUp, SemitoneDown, OctaveUp, OctaveDown, Rest, Back }

    private static readonly string[] NoteNames = ["Do", "Do♯", "Re", "Re♯", "Mi", "Fa", "Fa♯", "Sol", "Sol♯", "La", "La♯", "Si"];

    public static string NoteName(int midi) => L.T(NoteNames[((midi % 12) + 12) % 12]) + (midi / 12 - 1);
}
