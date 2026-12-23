using Ripieno.ScoreWriter.Model;

namespace Ripieno.ScoreWriter.Editing;

/// <summary>
/// The words slid along the notes from the box on (user, 4 Dec 2026: «far scorrere tutto a destra le sillabe oppure far
/// arretrare tutto il testo da lì dove mi trovo»): Ctrl+Tab = an empty place here, every syllable from here one note later;
/// Ctrl+Shift+Tab = the syllable here goes, every one after it one note earlier. One the undo of the other.
/// </summary>
public sealed partial class Editor
{
    /// <summary>
    /// Stanza <see cref="LyricVerse"/> slid by one note from <see cref="LyricNote"/> on: +1 later, -1 earlier. False = nothing
    /// done (no box, or +1 with a syllable already on the last note: it would have no note left).
    /// </summary>
    public bool ShiftLyrics(int direction)
    {
        if (LyricNote is not EventRef start || direction == 0) return false;
        var notes = new List<MusicEvent>();
        for (EventRef? c = start; c is EventRef r; c = NextLyricTarget(r))
            if (Get(r) is MusicEvent e) notes.Add(e);
        if (notes.Count == 0) return false;
        var words = notes.Select(e => e.LyricAt(LyricVerse)).ToList();
        if (direction > 0)
        {
            if (words[^1].Length > 0) return false;
            words.RemoveAt(words.Count - 1);
            words.Insert(0, "");
        }
        else
        {
            words.RemoveAt(0);
            words.Add("");
        }
        Checkpoint();
        for (int i = 0; i < notes.Count; i++) notes[i].SetLyric(LyricVerse, words[i]);
        Dirty = true;
        Notify();
        return true;
    }
}
