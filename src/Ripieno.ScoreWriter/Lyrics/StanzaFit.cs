namespace Ripieno.ScoreWriter.Lyrics;

/// <summary>
/// A stanza cut into as many sung syllables as stanza 1 has, the way a singer fits it (30 Nov 2026: stanzas printed as a
/// poem under the music, or dictated, came out with too many syllables: «Mi-o», «gra-zie a» where stanza 1 sings «Mio»,
/// «glo-ria‿a»). In order: a word stanza 1 sings whole stays whole; then, while there are too many syllables, two words
/// meet on one note where one ends and the next begins with a vowel (synalepha, «zie‿a»), first where no punctuation
/// stands between and nearest to where stanza 1 does the same; then the short words' hiatus closes («tu-o» → «tuo»).
/// Fewer syllables than stanza 1 stay so (the count tells the organist).
/// </summary>
public static class StanzaFit
{
    public const char Elision = '‿';

    private sealed class Piece
    {
        public string Text = "";
        public int Word;
        public bool Hiatus;     // the last two syllables of a short word sung apart («Di-o»): may close
        public bool Continues;  // its word goes on in the next piece
    }

    /// <summary>The syllables of <paramref name="text"/>, each with whether its word goes on after it.</summary>
    /// <param name="target">How many syllables stanza 1 has; 0 = no fitting.</param>
    /// <param name="firstStanza">Stanza 1 as written («Mio Si-gno-re, glo-ria‿a te!»), or null.</param>
    public static List<(string Text, bool Continues)> Fit(string text, int target, string? firstStanza = null)
    {
        var known = Known(firstStanza, out var modelElisions);
        var pieces = new List<Piece>();
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Where(w => w.Any(char.IsLetter)).ToList();
        for (int w = 0; w < words.Count; w++)
        {
            var cut = ItalianSyllables.HyphenateWord(words[w]).Split('-', StringSplitOptions.RemoveEmptyEntries).ToList();
            string key = Key(words[w]);
            bool hiatus = cut.Count >= 2 && key.Length <= 5 && IsVowelOnly(Letters(cut[^1])) && "iu".Contains(char.ToLowerInvariant(Letters(cut[^2]).LastOrDefault()));
            // stanza 1 sings this word in fewer syllables: close its last ones as it does
            // stanza 1 sings this word: as many syllables as there («Mio» whole, «Di-o» apart, never closed)
            if (known.TryGetValue(key, out int sung))
            {
                while (cut.Count > Math.Max(1, sung)) { cut[^2] += cut[^1]; cut.RemoveAt(cut.Count - 1); }
                hiatus = false;
            }
            for (int k = 0; k < cut.Count; k++)
                pieces.Add(new Piece { Text = cut[k], Word = w, Hiatus = hiatus && k == cut.Count - 2, Continues = k < cut.Count - 1 });
        }
        if (target > 0)
        {
            // synalephas, best first
            while (pieces.Count > target)
            {
                int best = -1;
                double bestScore = double.MaxValue;
                for (int i = 0; i + 1 < pieces.Count; i++)
                {
                    if (pieces[i].Word == pieces[i + 1].Word || !CanElide(pieces[i].Text, pieces[i + 1].Text)) continue;
                    char last = pieces[i].Text[^1];
                    double score = (char.IsLetter(last) ? 0 : 1000) + (modelElisions.Count == 0 ? i : modelElisions.Min(m => Math.Abs(m - i)));
                    if (score < bestScore) { bestScore = score; best = i; }
                }
                if (best < 0) break;
                pieces[best].Text += Elision + pieces[best + 1].Text;
                pieces[best].Word = pieces[best + 1].Word;
                pieces[best].Continues = pieces[best + 1].Continues;
                pieces.RemoveAt(best + 1);
            }
            // short words' hiatus, from the end
            for (int i = pieces.Count - 2; i >= 0 && pieces.Count > target; i--)
                if (pieces[i].Hiatus && pieces[i + 1].Word == pieces[i].Word)
                {
                    pieces[i].Text += pieces[i + 1].Text;
                    pieces[i].Hiatus = false;
                    pieces[i].Continues = pieces[i + 1].Continues;
                    pieces.RemoveAt(i + 1);
                }
        }
        return pieces.Select(p => (p.Text, p.Continues)).ToList();
    }

    /// <summary>Stanza 1's words with how many syllables it sings each in; the places of its synalephas (syllable index).</summary>
    private static Dictionary<string, int> Known(string? firstStanza, out List<int> elisions)
    {
        var known = new Dictionary<string, int>(StringComparer.Ordinal);
        elisions = [];
        if (string.IsNullOrWhiteSpace(firstStanza)) return known;
        int index = 0;
        foreach (var token in firstStanza.Replace("-", "- ").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (token == "_" || token == "_-") continue;
            if (token.Contains(Elision)) elisions.Add(index);
            index++;
        }
        // words: syllables joined again («Si-gno-re» = 3), synalephas apart
        foreach (var word in firstStanza.Replace(Elision, ' ').Replace("_-", "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (word == "_") continue;
            string key = Key(word.Replace("-", ""));
            int count = word.Split('-', StringSplitOptions.RemoveEmptyEntries).Length;
            if (key.Length > 0) known[key] = count;
        }
        return known;
    }

    /// <summary>
    /// Whether the last syllable of a word and the first of the next may meet on one note (synalepha, «glo-ria‿a»): the
    /// first ends with a vowel and no full stop, the next begins with a vowel (or h and a vowel). The one rule, for the
    /// stanzas fitted here and for the words sung over the music (<see cref="SungLyrics"/>).
    /// </summary>
    public static bool CanElide(string end, string next) =>
        EndsWithVowel(end) && StartsWithVowel(next) && end[^1] is not ('.' or '!' or '?' or ';' or ':');

    private static string Key(string word) => new string(word.Where(char.IsLetter).ToArray()).ToLowerInvariant();

    private static string Letters(string s) => new(s.Where(char.IsLetter).ToArray());

    private const string Vowels = "aeiouàèéìíòóùú";

    private static bool IsVowelOnly(string s) => s.Length == 1 && Vowels.Contains(char.ToLowerInvariant(s[0]));

    private static bool EndsWithVowel(string s) => Letters(s) is { Length: > 0 } l && Vowels.Contains(char.ToLowerInvariant(l[^1]));

    private static bool StartsWithVowel(string s)
    {
        string l = Letters(s).ToLowerInvariant();
        return l.Length > 0 && (Vowels.Contains(l[0]) || (l.Length > 1 && l[0] == 'h' && Vowels.Contains(l[1])));
    }
}
