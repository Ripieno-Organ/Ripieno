using System.Text;

namespace Ripieno.ScoreWriter.Lyrics;

/// <summary>
/// Italian words cut into sung syllables, «A-ve Ma-ri-a», for a stanza dictated aloud (30 Nov 2026, user: «detti la
/// strofa a voce e ripieno la mette sulle note»). A language rule in the code on purpose, unlike the words read from a
/// scan (those come from the ink): dictation gives words, not syllables. The organist sees the cut and corrects it
/// before it goes on the notes.
/// <para>The school rules: a consonant between vowels goes with the next one (a-mo-re); a double consonant is split
/// (at-to, ac-qua); a group that can begin a word goes with the next vowel (pa-sta, ma-gro, fi-glio, Si-gno-re, cin-que),
/// otherwise the first consonant stays behind (par-te, cam-po). Two strong vowels (a, e, o, or any accented one) are
/// two syllables (po-e-ta); an unstressed i or u stays with its vowel (cie-lo, tuoi, glo-ria), except at the end of a
/// short word after a consonant, where hymns sing it apart (Di-o, mi-o, Ma-ri-a), and between two weak vowels before a
/// vowel (Al-le-lu-ia, a-iu-to).</para>
/// </summary>
public static class ItalianSyllables
{
    private const string Strong = "aeoàèéìíòóùú";
    private const string Weak = "iu";
    private const string Liquids = "lr";
    private const string TakeLiquid = "bcdfgptv";

    /// <summary>The text with every word cut by «-» (spaces between words kept as one space).</summary>
    public static string Hyphenate(string text) =>
        string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(HyphenateWord));

    /// <summary>One word cut by «-»; punctuation around it and elided articles («l'», «dell'») stay attached.</summary>
    public static string HyphenateWord(string word)
    {
        int start = 0, end = word.Length;
        while (start < end && !char.IsLetter(word[start])) start++;
        while (end > start && !char.IsLetter(word[end - 1])) end--;
        if (start >= end) return word;
        string core = word[start..end];
        // «l'amore», «quest'oggi»: what comes before the last apostrophe joins the first syllable after it
        int apostrophe = core.LastIndexOfAny(['\'', '’']);
        string prefix = apostrophe >= 0 ? core[..(apostrophe + 1)] : "";
        string rest = apostrophe >= 0 ? core[(apostrophe + 1)..] : core;
        var syllables = Cut(rest);
        if (syllables.Count == 0) return word;
        syllables[0] = prefix + syllables[0];
        return word[..start] + string.Join("-", syllables) + word[end..];
    }

    /// <summary>The syllables of a word made of letters only.</summary>
    public static List<string> Cut(string word)
    {
        if (word.Length == 0) return [];
        string lower = word.ToLowerInvariant();
        var kind = Classify(lower);
        // The places where a new syllable starts
        var starts = new List<int> { 0 };
        int i = 0;
        while (i < word.Length && kind[i] != 'V') i++;
        while (i < word.Length)
        {
            // a group of vowels, then the consonants up to the next vowel
            int groupStart = i;
            while (i < word.Length && kind[i] == 'V') i++;
            SplitVowels(lower, groupStart, i, word.Length, kind, starts);
            int clusterStart = i;
            while (i < word.Length && kind[i] != 'V') i++;
            if (i >= word.Length) break;   // consonants at the end stay with the last syllable
            starts.Add(clusterStart + OnsetStart(lower, kind, clusterStart, i));
        }
        var result = new List<string>();
        for (int k = 0; k < starts.Count; k++)
        {
            int to = k + 1 < starts.Count ? starts[k + 1] : word.Length;
            if (to > starts[k]) result.Add(word[starts[k]..to]);
        }
        return result;
    }

    /// <summary>V = vowel, C = consonant; the u of «qu»/«gu» before a vowel is a consonant (W).</summary>
    private static char[] Classify(string w)
    {
        var kind = new char[w.Length];
        for (int i = 0; i < w.Length; i++)
        {
            char c = w[i];
            bool vowel = Strong.Contains(c) || Weak.Contains(c) || c == 'y';
            if (c == 'u' && i > 0 && (w[i - 1] == 'q' || w[i - 1] == 'g') && i + 1 < w.Length && IsVowel(w[i + 1])) vowel = false;
            kind[i] = vowel ? 'V' : (c == 'u' ? 'W' : 'C');
        }
        return kind;
    }

    private static bool IsVowel(char c) => Strong.Contains(c) || Weak.Contains(c);

    private static bool IsStrong(char c) => Strong.Contains(c);

    /// <summary>Where the next syllable begins inside a group of consonants (offset from its start).</summary>
    private static int OnsetStart(string w, char[] kind, int from, int to)
    {
        int length = to - from;
        if (length == 1) return 0;
        // a double consonant is split (at-to, ac-qua: c before q counts as doubled)
        if (w[from] == w[from + 1] || (w[from] == 'c' && w[from + 1] == 'q')) return 1;
        for (int k = 0; k < length; k++)
            if (ValidOnset(w.Substring(from + k, length - k))) return k;
        return length - 1;
    }

    /// <summary>A group of consonants a word can begin with.</summary>
    private static bool ValidOnset(string g)
    {
        if (g.Length == 0) return false;
        if (g[0] == 's' && g.Length > 1 && g[1] != 's') return ValidOnset(g[1..]) || g.Length == 2;
        if (g.Length == 1) return true;
        if (g.Length == 2)
            return (TakeLiquid.Contains(g[0]) && Liquids.Contains(g[1]))
                   || g is "ch" or "gh" or "gn" or "gl" or "qu" or "gu" or "ps" or "pn";
        return g is "chr" or "sch" or "sgh";
    }

    /// <summary>The syllable breaks inside a group of vowels [from, to) of a word <paramref name="length"/> letters long.</summary>
    private static void SplitVowels(string w, int from, int to, int length, char[] kind, List<int> starts)
    {
        for (int k = from + 1; k < to; k++)
        {
            char left = w[k - 1], right = w[k];
            bool split;
            if (IsStrong(left) && IsStrong(right)) split = true;                                            // po-e-ta
            else if (IsStrong(left) && !IsStrong(right)) split = k + 1 < to;                                   // a-iu-to, mai
            else if (!IsStrong(left) && !IsStrong(right)) split = k + 1 < to;                                  // lu-ia
            else split = SungApart(w, k - 1, to, length);                                                      // Di-o
            if (split) starts.Add(k);
        }
    }

    /// <summary>
    /// An unstressed i/u before a vowel sung as a syllable of its own: at the end of a word of up to five letters, after a
    /// consonant that does not silence it (c, g, sc: «già», «ciò» are one syllable).
    /// </summary>
    private static bool SungApart(string w, int weak, int groupEnd, int length)
    {
        if (groupEnd != length || groupEnd - weak != 2 || length > 5 || weak == 0) return false;   // «tuoi», «suoi» stay one
        char before = w[weak - 1];
        if (IsVowel(before)) return false;
        if (w[weak] == 'i' && (before == 'c' || before == 'g')) return false;
        if (w[weak] == 'u' && before == 'q') return false;
        return true;
    }
}
