using Ripieno.ScoreWriter.Model;

namespace Ripieno.ScoreWriter.Editing;

/// <summary>
/// Words typed straight on the score, a syllable under each note (5 Dec 2026, user: «sarebbe meglio poterlo inserire
/// direttamente nella partitura perché almeno so dove si inserisce e so quando mettere le legature e lo stacco sillabe»),
/// as MuseScore's Ctrl+L. The page shows a box under <see cref="LyricNote"/>; the keys of the box call these commands:
/// space = word ended, «-» = the word goes on, «_» = the syllable is held on the next note (melisma), Backspace on an
/// empty box = back, up/down = stanza. Rules of the canto's words kept: a box emptied and left deletes nothing, only
/// <see cref="ClearLyric"/> (Invio on an empty box) takes a syllable away.
/// </summary>
public sealed partial class Editor
{
    /// <summary>The note whose syllable is being typed, null = not typing words.</summary>
    public EventRef? LyricNote { get; private set; }

    /// <summary>The stanza being typed (0 = stanza 1).</summary>
    public int LyricVerse { get; private set; }

    public const int MaxVerses = 6;

    /// <summary>
    /// Starts typing words on the note chosen (or the first sung note after it); with nothing chosen, on the first note of the
    /// sung staff (the organ's right hand when there is none). False = no note to put a syllable on.
    /// </summary>
    public bool StartLyricEntry(int verse = 0)
    {
        EventRef? from = Selected;
        if (from == null)
        {
            int staff = Score.FirstSung >= 0 ? Score.FirstSung : Math.Max(0, Score.StaffNamed(Score.RightHand));
            from = new EventRef(0, staff, 0, 0);
        }
        EventRef? at = from is EventRef f && IsLyricTarget(f) ? f : from is EventRef g ? NextLyricTarget(g) : null;
        if (at is not EventRef r) return false;
        if (InputMode) InputMode = false;
        LyricVerse = Math.Clamp(verse, 0, MaxVerses - 1);
        GoToLyricNote(r);
        return true;
    }

    public void EndLyricEntry()
    {
        if (LyricNote == null) return;
        LyricNote = null;
        Notify();
    }

    /// <summary>The syllable already on the note, as shown in the box (without the hyphen that joins it to the next).</summary>
    public string LyricBoxText => LyricNote is EventRef r && Get(r) is MusicEvent e ? Bare(e.LyricAt(LyricVerse)) : "";

    /// <summary>Whether the syllable on the note goes on into the next one (a hyphen after it).</summary>
    public bool LyricContinues => LyricNote is EventRef r && Get(r) is MusicEvent e && e.LyricAt(LyricVerse).EndsWith('-');

    static string Bare(string syllable) => syllable.EndsWith('-') ? syllable[..^1] : syllable;

    /// <summary>
    /// The box left with <paramref name="how"/>: ' ' = the word ends here, '-' = the word goes on, '_' = the syllable is held
    /// on the next note too (that note stays without syllable). <paramref name="text"/> empty = the note keeps what it had
    /// (with '_' it is itself held: its syllable goes). Moves on; false = it was the last sung note.
    /// </summary>
    public bool CommitLyric(string text, char how)
    {
        if (LyricNote is not EventRef r || Get(r) is not MusicEvent e) return false;
        text = text.Trim().Replace(' ', '‿');   // two words on one note are an elision, as MuseScore's Ctrl+space
        string old = e.LyricAt(LyricVerse);
        string now = how switch
        {
            '-' when text.Length > 0 => text + "-",
            '-' => old.Length > 0 ? Bare(old) + "-" : "",
            '_' when text.Length > 0 => text,
            '_' => "",
            _ when text.Length > 0 => text,
            _ => old,
        };
        if (now != old) { Checkpoint(); e.SetLyric(LyricVerse, now); Dirty = true; }
        var next = NextLyricTarget(r);
        // '_' after a syllable: the next note is held on it, the box goes one note further
        if (how == '_' && text.Length > 0 && next is EventRef held && Get(held) is MusicEvent he)
        {
            if (he.LyricAt(LyricVerse).Length > 0) { if (now == old) Checkpoint(); he.SetLyric(LyricVerse, ""); Dirty = true; }
            next = NextLyricTarget(held);
        }
        if (next is EventRef n) { GoToLyricNote(n); return true; }
        Notify();
        return false;
    }

    /// <summary>
    /// Invio or Esc: what is in the box is written (a syllable that went on into the next keeps its hyphen) and typing ends.
    /// An empty box with Invio takes the syllable away (<paramref name="emptyDeletes"/>), with Esc it leaves it.
    /// </summary>
    public void FinishLyricEntry(string text, bool emptyDeletes)
    {
        WriteLyricHere(text, emptyDeletes);
        LyricNote = null;
        Notify();
    }

    /// <summary>What is in the box written on the note, the box staying there (before changing stanza).</summary>
    public void WriteLyricHere(string text, bool emptyDeletes = false)
    {
        if (LyricNote is not EventRef r || Get(r) is not MusicEvent e) return;
        text = text.Trim().Replace(' ', '‿');
        string old = e.LyricAt(LyricVerse);
        string now = text.Length > 0 ? (old.EndsWith('-') ? text + "-" : text) : emptyDeletes ? "" : old;
        if (now != old) { Checkpoint(); e.SetLyric(LyricVerse, now); Dirty = true; }
    }

    /// <summary>
    /// Tab: what is in the box written as it is (a syllable that went on into the next keeps its hyphen) and the box on the
    /// next sung note (4 Dec 2026, user: Tab on «com» of «com-pa» took the hyphen away). False = it was the last note.
    /// </summary>
    public bool LyricNext(string text)
    {
        if (LyricNote is not EventRef r) return false;
        WriteLyricHere(text);
        if (NextLyricTarget(r) is EventRef n) { GoToLyricNote(n); return true; }
        Notify();
        return false;
    }

    /// <summary>Backspace on an empty box: back to the sung note before (its syllable shown to correct it).</summary>
    public bool LyricBack()
    {
        if (LyricNote is not EventRef r || PrevLyricTarget(r) is not EventRef p) return false;
        GoToLyricNote(p);
        return true;
    }

    /// <summary>Up/down: the stanza above or below, on the same note.</summary>
    public void LyricVerseMove(int delta)
    {
        if (LyricNote == null) return;
        LyricVerse = Math.Clamp(LyricVerse + delta, 0, MaxVerses - 1);
        Notify();
    }

    /// <summary>Invio on an emptied box: the syllable of the note is taken away (the only way a box deletes).</summary>
    public void ClearLyric()
    {
        if (LyricNote is not EventRef r || Get(r) is not MusicEvent e || e.LyricAt(LyricVerse).Length == 0) return;
        Checkpoint();
        e.SetLyric(LyricVerse, "");
        Commit();
    }

    /// <summary>The box moved by hand to a note touched on the score.</summary>
    public bool MoveLyricTo(EventRef r)
    {
        if (!IsLyricTarget(r)) return false;
        GoToLyricNote(r);
        return true;
    }

    void GoToLyricNote(EventRef r)
    {
        LyricNote = r;
        Selected = r; RangeEnd = null; NoteIndex = -1;
        Notify();
        // the note heard as the box comes to it: the organist hears where the syllable goes (user, 4 Dec 2026)
        if (Get(r) is MusicEvent e) PlayEvent(e, r.Staff);
    }

    // ---------- the sung notes, in order (one owner: LyricTargets and the dictation go through these) ----------

    /// <summary>A note that takes a syllable: not a rest, not the tied continuation of the note before.</summary>
    bool IsLyricTarget(EventRef r) => Get(r) is MusicEvent e && !e.IsRest && !IsTiedContinuation(r, e);

    EventRef? NextLyricTarget(EventRef r)
    {
        for (var c = NextRef(r); c is EventRef n; c = NextRef(n))
            if (IsLyricTarget(n)) return n;
        return null;
    }

    EventRef? PrevLyricTarget(EventRef r)
    {
        for (var c = PrevRef(r); c is EventRef p; c = PrevRef(p))
            if (IsLyricTarget(p)) return p;
        return null;
    }
}
