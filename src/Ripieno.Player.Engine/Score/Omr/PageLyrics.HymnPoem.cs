using Ripieno.ScoreWriter.Lyrics;

namespace Ripieno.Player.Engine.Score.Omr;

/// <summary>
/// The stanzas of a hymn printed as a poem under the music (30 Nov 2026, user: «alcune strofe sono scritte fuori dalla
/// musica»): stanza 1 (or the first ones) stands under the notes, the others are printed below the last system. A
/// stanza under the notes says which notes take a syllable (its held notes and notes without words stay so); every
/// stanza of the poem is cut into syllables, fitted to that count as a singer does (StanzaFit: synalephas, short words)
/// and laid on those notes in order, following the stanza under the notes it fits best (the stanzas under the notes
/// may differ: one holds a note where another sings a syllable). A count that still differs becomes a doubt.
/// </summary>
public static partial class PageLyrics
{
    private static void ReadHymnPoem(List<Block> blocks, Dictionary<int, PageInk?> inks, PaddleOcr ocr,
        Dictionary<(int Part, int Staff), List<StanzaWords.PageSyllable>> syllables, HashSet<int> used, List<string> doubts, CancellationToken cancel)
    {
        // The staff that carries the words: the one with most syllables read under the music
        var sung = syllables.Where(s => s.Value.Count > 0).OrderByDescending(s => s.Value.Count).Select(s => (KeyValuePair<(int Part, int Staff), List<StanzaWords.PageSyllable>>?)s).FirstOrDefault();
        if (sung is not { } words) return;
        var last = blocks.LastOrDefault(b => b.Rows.Count > 0 && b.Part == words.Key.Part && b.StaffInPart == words.Key.Staff);
        if (last == null || inks.GetValueOrDefault(last.Sheet.Number) is not { } ink) return;
        // Every stanza read under the music is a possible model: its notes with a syllable, and how its words are fitted
        var models = words.Value.GroupBy(s => s.Stanza).OrderBy(g => g.Key).Select(g =>
        {
            var sung = g.DistinctBy(s => (s.Measure, s.Column)).OrderBy(s => s.Measure).ThenBy(s => s.Column).ToList();
            return (Number: g.Key, Notes: sung.Select(s => (s.Measure, s.Column)).ToList(), Text: string.Concat(sung.Select(s => s.Text + (s.Continues ? "-" : " "))));
        }).ToList();
        if (models.Count == 0) return;

        foreach (var stanza in FindStanzas(last, ink, ocr, cancel).Where(s => !used.Contains(s.Number)).GroupBy(s => s.Number).Select(g => g.First()))
        {
            string text = string.Join(" ", stanza.Lines.Select(l => l.Text));
            // The model it fits best: the count of syllables nearest, then the fewest words joined or closed to get there
            var best = models.Select(m =>
            {
                var fit = StanzaFit.Fit(text, m.Notes.Count, m.Text);
                int joined = StanzaFit.Fit(text, 0, m.Text).Count - fit.Count;
                return (Model: m, Fit: fit, Score: (Math.Abs(fit.Count - m.Notes.Count), joined, m.Number));
            }).MinBy(x => x.Score);
            var notes = best.Model.Notes;
            var pieces = best.Fit.Select(p => (Text: p.Text.Replace(StanzaFit.Elision, Elision), p.Continues)).ToList();
            for (int k = 0; k < pieces.Count && k < notes.Count; k++)
                words.Value.Add(new StanzaWords.PageSyllable(notes[k].Measure, notes[k].Column, stanza.Number, pieces[k].Text, pieces[k].Continues));
            Trace?.Invoke($"  strofa {stanza.Number} sotto la musica (come la strofa {best.Model.Number}): {string.Join(" | ", pieces.Select(p => p.Text + (p.Continues ? "-" : "")))}");
            if (pieces.Count != notes.Count)
                doubts.Add(L.F("strofa {0}: {1} sillabe, la strofa {2} ne ha {3}; messa sulle stesse note, da controllare", stanza.Number, pieces.Count, best.Model.Number, notes.Count));
        }
    }
}
