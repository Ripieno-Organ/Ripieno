using Ripieno.ScoreWriter.Lyrics;
using Ripieno.ScoreWriter.Model;

namespace Ripieno.ScoreWriter.Editing;

/// <summary>
/// Where a dictated stanza goes (30 Nov 2026, user: «come sai da dove partire?»): from the note selected, else from the bar
/// where the organist is (4 Dec 2026); with nothing
/// selected, from the first note of the sung line - the staff named «Canto», else the top staff - in the voice chosen
/// (voice 1 when that one is empty; 20 Dec 2026).
/// </summary>
public sealed partial class Editor
{
    /// <summary>The note the words start from, choosing the first sung note when nothing is selected. False = no note at all.</summary>
    public bool EnsureLyricStart()
    {
        // The voice chosen (F1-F4 / «Voci dell'organo») wins over the voice of the note selected (20 Dec 2026, user: blue
        // voice chosen, a green note still selected, the sung words went on the green notes)
        if (Selected is EventRef r && r.Voice == Voice && Get(r) is MusicEvent e && !e.IsRest && (Score.IsSung(r.Staff) || Score.FirstSung < 0)) return true;
        // Where the organist is (user, 4 Dec 2026: «mi parte da capo ma deve partire dove sono»): a rest or a whole bar
        // chosen, a place touched, the cursor, also on an organ staff: from the sung line's first note in that bar on
        EventRef? at = Selected ?? (InputMode ? Cursor : null);
        int staff = at is EventRef p && p.Staff < Score.Staves.Count && (Score.IsSung(p.Staff) || Score.FirstSung < 0) ? p.Staff : Math.Max(0, Score.FirstSung);
        // the voice chosen, voice 1 when that one has no note at all on this staff
        int voice = FirstNoteFrom(staff, Voice, 0, 0) != null ? Voice : 0;
        if (at is EventRef place && place.Measure < Score.Measures.Count)
        {
            int tick = place.Tick;   // the same moment of the bar on the sung line
            if ((FirstNoteFrom(staff, voice, place.Measure, tick) ?? FirstNoteFrom(staff, voice, place.Measure, 0)) is EventRef here) { Choose(here); return true; }
        }
        if (FirstNoteFrom(staff, voice, 0, 0) is EventRef first) { Choose(first); return true; }
        return false;

        void Choose(EventRef note)
        {
            if (InputMode) InputMode = false;
            Select(note, -1, extend: false);
        }
    }

    /// <summary>The first note (not a rest) of voice <paramref name="v"/> of <paramref name="staff"/> from bar <paramref name="measure"/>, tick <paramref name="tick"/> on.</summary>
    EventRef? FirstNoteFrom(int staff, int v, int measure, int tick)
    {
        for (int m = measure; m < Score.Measures.Count; m++)
        {
            var voice = Score.Measures[m].Staves[staff].Voice(v);
            var starts = VoiceOps.Starts(voice);
            for (int i = 0; i < voice.Count; i++)
                if (!voice[i].IsRest && (m > measure || starts[i] >= tick)) return new EventRef(m, staff, v, starts[i]);
        }
        return null;
    }

    /// <summary>How many notes can take a syllable from the selection on (rests and tied continuations skipped).</summary>
    public int LyricNoteCount() => LyricTargets().Count();

    /// <summary>
    /// The notes that can take a syllable, from the selection on, as they are heard when the music starts from the selected
    /// note's bar («Canta con la musica»): when each starts and ends (ms, fermatas and «rit.» as the player plays them:
    /// 19 Dec 2026, the written tick put every note after a fermata too early) and its pitch (the top note of the chord).
    /// </summary>
    public List<SungNote> LyricNotesHeard()
    {
        var notes = new List<SungNote>();
        if (Selected is not EventRef first) return notes;
        var moment = Playback.ScorePlayer.MomentOf(Score, first.Measure);
        double msPerTick = Playback.ScorePlayer.MsPerTick(Score);
        double last = 0;
        foreach (var (r, e) in LyricTargets())
        {
            // a bar the player does not reach from here (a volta of another pass): right after the note before
            double start = moment(r.Measure, r.Tick) ?? last;
            double end = moment(r.Measure, r.Tick + TiedTicks(r, e)) ?? start + TiedTicks(r, e) * msPerTick;
            int midi = e.Notes.Count > 0 ? e.Notes.Max(n => n.Pitch.Midi) : 60;
            notes.Add(new SungNote(start, Math.Max(start + 1, end), midi));
            last = end;
        }
        return notes;
    }

    /// <summary>A note's length with the notes tied to it in the same bar (a tie over the bar line ends at the bar's end).</summary>
    int TiedTicks(EventRef r, MusicEvent e)
    {
        int ticks = e.Ticks;
        var at = r;
        var ev = e;
        while (ev.Notes.Count > 0 && ev.Notes.All(n => n.Tie) && NextRef(at) is EventRef n && n.Measure == r.Measure && Get(n) is MusicEvent next && IsTiedContinuation(n, next))
        {
            ticks += next.Ticks;
            at = n; ev = next;
        }
        return ticks;
    }

    /// <summary>
    /// Note by note from the selection, whether stanza <paramref name="verse"/> (0 = the first) has a syllable there: the
    /// model the other stanzas follow. Null when that stanza has no words on these notes.
    /// </summary>
    public List<bool>? SyllablePattern(int verse = 0)
    {
        var pattern = LyricTargets().Select(t => t.Ev.LyricAt(verse).Length > 0).ToList();
        int last = pattern.FindLastIndex(x => x);
        return last < 0 ? null : pattern.Take(last + 1).ToList();
    }

    /// <summary>Where the words start, said for the organist: «battuta 3, Canto».</summary>
    public string LyricStartText()
    {
        if (Selected is not EventRef r) return "";
        string name = Score.ShownName(Score.Staves[r.Staff].Name);
        if (string.IsNullOrEmpty(name)) name = L.F("rigo {0}", r.Staff + 1);
        return L.F("battuta {0}, {1}", Score.MeasureNumber(r.Measure), name);
    }
}
