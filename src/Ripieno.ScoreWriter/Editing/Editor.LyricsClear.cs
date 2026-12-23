using Ripieno.ScoreWriter.Model;

namespace Ripieno.ScoreWriter.Editing;

/// <summary>
/// Every word of the score taken away at once (user, 4 Dec 2026: «detto cantando e vedo che ha fatto un macello, lo
/// cancello tutto»): one stanza or all of them, on every staff and voice, one undo step.
/// </summary>
public sealed partial class Editor
{
    /// <summary>How many stanzas the score has words for (0 = none).</summary>
    public int StanzaCount() => Score.Measures.SelectMany(m => m.Staves)
        .SelectMany(s => Enumerable.Range(0, StaffMeasure.VoiceCount).SelectMany(s.Voice))
        .Select(e => e.Lyrics.FindLastIndex(l => l.Length > 0) + 1).DefaultIfEmpty(0).Max();

    /// <summary>Stanza <paramref name="verse"/> (0 = the first) taken away, or every stanza when null. Returns the syllables taken.</summary>
    public int ClearAllLyrics(int? verse)
    {
        var events = Score.Measures.SelectMany(m => m.Staves)
            .SelectMany(s => Enumerable.Range(0, StaffMeasure.VoiceCount).SelectMany(s.Voice)).ToList();
        int taken = events.Sum(e => verse is int v ? (e.LyricAt(v).Length > 0 ? 1 : 0) : e.Lyrics.Count(l => l.Length > 0));
        if (taken == 0) return 0;
        Checkpoint();
        foreach (var e in events)
        {
            if (verse is int v) e.SetLyric(v, "");
            else e.Lyrics.Clear();
        }
        if (LyricNote != null) LyricNote = null;
        Commit();
        return taken;
    }
}
