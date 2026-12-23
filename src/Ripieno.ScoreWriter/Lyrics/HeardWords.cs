namespace Ripieno.ScoreWriter.Lyrics;

/// <summary>
/// What Whisper writes that nobody sang (19 Dec 2026, dictation review): on music, silence or a breath it is known to
/// invent the closing lines of the subtitled videos it learnt from («Sottotitoli a cura di QTSS», «Grazie per la
/// visione»), or to name the sound («[Musica]», «♪»); and a word may come out timed after the take ended. Every word kept
/// goes on a note, so these are taken away first.
/// </summary>
public static class HeardWords
{
    /// <summary>Words that open an invented line: they go with the words said right after them.</summary>
    private static readonly string[] Openers = ["sottotitoli", "sottotitolato", "sottotitolazione", "qtss", "amara"];

    /// <summary>Whole invented lines.</summary>
    private static readonly string[][] Lines =
    [
        ["grazie", "per", "la", "visione"], ["grazie", "a", "tutti", "per", "la", "visione"],
        ["iscriviti", "al", "canale"], ["iscrivetevi", "al", "canale"],
    ];

    /// <param name="takeMs">How long the take lasted: a word said to start after it is not in it.</param>
    public static List<HeardWord> Clean(IReadOnlyList<HeardWord> words, double takeMs)
    {
        var keys = words.Select(w => Key(w.Word)).ToList();
        var drop = new bool[words.Count];
        for (int i = 0; i < words.Count; i++)
        {
            if (words[i].StartMs > takeMs || keys[i].Length == 0 || words[i].Word.IndexOfAny(['[', '(', '*', '♪']) >= 0) drop[i] = true;
            if (Openers.Contains(keys[i]))
                for (int k = i; k < words.Count && (k == i || words[k].StartMs - words[k - 1].StartMs < 1500); k++) drop[k] = true;
            foreach (var line in Lines)
                if (i + line.Length <= words.Count && line.Select((w, k) => keys[i + k] == w).All(x => x))
                    for (int k = i; k < i + line.Length; k++) drop[k] = true;
        }
        return words.Where((_, i) => !drop[i]).ToList();
    }

    /// <summary>The first run of letters of a word, in small letters («Sottotitoli» = «sottotitoli», «amara.org» = «amara»).</summary>
    private static string Key(string word) =>
        new(word.ToLowerInvariant().SkipWhile(c => !char.IsLetter(c)).TakeWhile(char.IsLetter).ToArray());
}
