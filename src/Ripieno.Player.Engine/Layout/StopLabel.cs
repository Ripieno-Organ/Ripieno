using System.Globalization;
using System.Text.RegularExpressions;

namespace Ripieno.Player.Engine.Layout;

/// <summary>
/// The lettering of a stop piece as a console builder would engrave it: "P - SUBBASS 16" becomes
/// "Subbass" over "16'". The division code in front goes (the jamb already says which division
/// it is), shouting capitals become title case, and a bare footage gets its foot mark.
/// </summary>
public sealed record StopLabel(string Name, string Footage)
{
    // "P - ", "HW: ", "Pos.: " - a short division code (at most 4 letters) and a separator
    private static readonly Regex Prefix = new(@"^\s*\p{L}{1,4}\.?\s*[-–:]\s+(?=\S)", RegexOptions.CultureInvariant);

    // Ranks of a mixture: "4f.", "3fach", "IV", "3 rangs"
    private static readonly Regex Ranks = new(@"\s+(\d+\s*(?:f\.?|fach|fache|rangs?|rg\.?|r\.)|[IVX]+)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    // "8", "16'", "1 3/5", "10 2/3'", "2/3", "8 ft"
    private static readonly Regex Feet = new(@"\s+(\d+(?:\s+\d+/\d+)?|\d+/\d+)\s*('|’|ft\.?)?$", RegexOptions.CultureInvariant);

    // Where a number is the count of ranks, never a footage
    private static readonly string[] Mixtures =
    [
        "mixtur", "mixture", "scharf", "cymbel", "zimbel", "cimbel", "fourniture", "cymbale", "plein", "ripieno",
        "cornet", "kornett", "sesqui", "sexqui", "rausch", "terzian", "tertian", "acuta", "akuta", "harmonia", "progressio",
    ];

    private static readonly HashSet<string> Particles = new(StringComparer.Ordinal)
    {
        "di", "da", "de", "del", "della", "du", "des", "d'", "la", "le", "et", "e", "à", "a", "zu", "von", "an", "and", "of",
    };

    // Names written by converters (Forcalquier: "DrawStop P. Flute 4", "DrawStop 1. Prestant"): the object kind in front,
    // then a division code made of one or two digits or capitals and a dot (6 Nov 2026: the red initial fell on that "D")
    private static readonly Regex ObjectKind = new(@"^\s*Draw\s?Stops?\s+(?=\S)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex DottedCode = new(@"^(?:\d{1,2}|\p{Lu}{1,2})\.\s+(?=\p{L})", RegexOptions.CultureInvariant);

    // Short words that are real stop names, never a division mark ("VOX humana", "COR anglais")
    private static readonly HashSet<string> NotMarks = new(StringComparer.OrdinalIgnoreCase) { "vox", "voix", "voce", "cor", "tuba", "oboe", "ob", "bass", "horn", "viol", "fife", "sub", "fern", "open" };

    /// <summary>
    /// The division marks a division's stops carry in front with no separator (12-13 Dec 2026, user: «Ped Sw Dw … togli»:
    /// «Ped Subbass 16'», «HW Mixtur», «OW Principal», «M. Quint», Azzio «POS», «GO»): a first word that is a short mark
    /// (up to 4 letters: all capitals, or ending with a dot, or two letters, or the start of the division's name such as
    /// «Ped» of «Pedal») and that at least two stops of the division carry (or the only one). A real word such as
    /// «Voix céleste» or «Unione II-I» is never a mark.
    /// </summary>
    public static IReadOnlySet<string> DivisionMarks(string divisionName, IEnumerable<string> stopNames)
    {
        var names = stopNames.Select(n => n.Trim()).Where(n => n.Length > 0).ToList();
        string division = new string(divisionName.Where(char.IsLetter).ToArray());
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            int space = name.IndexOf(' ');
            if (space <= 0 || space == name.Length - 1) continue;
            string word = name[..space];
            string core = word.TrimEnd('.');
            if (core.Length is < 1 or > 4 || !core.All(char.IsLetter) || NotMarks.Contains(core)) continue;
            bool mark = core.All(char.IsUpper) || word.EndsWith('.') || core.Length == 2
                || core.Length >= 2 && division.StartsWith(core, StringComparison.OrdinalIgnoreCase);
            if (mark) counts[word] = counts.GetValueOrDefault(word) + 1;
        }
        return counts.Where(c => c.Value >= 2 || names.Count == 1).Select(c => c.Key).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// The name without the division mark in front (<see cref="DivisionMarks"/>), the rest untouched. The separator after
    /// the mark goes with it (28 Dec 2026, NEOCLASSIC: «P - UNTERSATZ 32» was engraved «- Untersatz 32'»).
    /// </summary>
    public static string WithoutMark(string raw, IReadOnlySet<string> marks)
    {
        string name = raw.Trim();
        int space = name.IndexOf(' ');
        if (space <= 0 || !marks.Contains(name[..space])) return name;
        string rest = name[(space + 1)..].TrimStart();
        string bare = rest.TrimStart('-', '–', ':').TrimStart();
        // (only a separator standing alone: «P -Flöte» is not one, and a name made of the separator alone stays)
        return bare.Length > 0 && rest.Length > bare.Length && char.IsWhiteSpace(rest[rest.Length - bare.Length - 1]) ? bare : rest;
    }

    public static StopLabel Parse(string raw)
    {
        string text = raw.Trim();
        if (ObjectKind.IsMatch(text)) text = DottedCode.Replace(ObjectKind.Replace(text, "", 1), "", 1);
        string stripped = Prefix.Replace(text, "", 1);
        if (stripped.Trim().Length > 0) text = stripped.Trim();

        string footage = "";
        if (Feet.Match(text) is { Success: true } feet && feet.Index > 0)
        {
            string number = feet.Groups[1].Value;
            text = text[..feet.Index].TrimEnd();
            bool mixture = Mixtures.Any(m => text.Contains(m, StringComparison.OrdinalIgnoreCase));
            footage = mixture && feet.Groups[2].Length == 0 ? number : number + "'";
        }
        else if (Ranks.Match(text) is { Success: true } ranks && ranks.Index > 0)
        {
            footage = ranks.Groups[1].Value;
            text = text[..ranks.Index].TrimEnd();
        }
        return new StopLabel(Shouting(text) ? TitleCase(text) : text, footage);
    }

    /// <summary>The name with the footage under it, or on the same line kept together by a non-breaking space.</summary>
    public string Text(bool footageOnOwnLine, bool broken = false) =>
        Footage.Length == 0 ? (broken ? BrokenName() : Name) : (broken ? BrokenName() : Name) + (footageOnOwnLine ? "\n" : " ") + Footage.Replace(' ', ' ');

    /// <summary>Words longer than this many letters, with no space or hyphen, are broken in two with a hyphen.</summary>
    private const int LongWord = 12;

    /// <summary>
    /// The name for a small plate: a line break right after each hyphen ("Flûte-Harmonique" over two lines) and
    /// a very long word cut in two with a hyphen at a syllable-like point, so the lettering can stay large.
    /// </summary>
    public string BrokenName() => string.Join(' ', Name.Split(' ').Select(BreakWord));

    private static string BreakWord(string word)
    {
        // (not between two numbers: «Ripieno 3-4 file» is a count, never «3-» over «4»)
        if (Regex.IsMatch(word, @"^\d+-\d+$")) return word;
        if (word.Contains('-'))
        {
            var parts = word.Split('-', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length > 1 ? string.Join("-\n", parts) : word;
        }
        if (word.Length < LongWord) return word;
        const string vowels = "aeiouyàèéìòùâêîôûäöü";
        int mid = word.Length / 2, best = -1;
        for (int d = 0; d <= mid - 3 && best < 0; d++)
            foreach (int i in new[] { mid - d, mid + d })
                if (i >= 3 && i <= word.Length - 3 && vowels.Contains(char.ToLowerInvariant(word[i - 1])) && !vowels.Contains(char.ToLowerInvariant(word[i])))
                {
                    best = i;
                    break;
                }
        if (best < 0) best = mid;
        // a double consonant splits between its two letters, and so do «l», «r», «m», «n» before another consonant:
        // «Sesquial-tera», never «Sesquia-ltera» (29 Dec 2026)
        else if (word[best] == word[best + 1] || ("lrmn".Contains(char.ToLowerInvariant(word[best])) && !vowels.Contains(char.ToLowerInvariant(word[best + 1])))) best++;
        return word[..best] + "-\n" + word[best..];
    }

    /// <summary>All the letters are capitals (roman numerals alone do not count).</summary>
    private static bool Shouting(string text)
    {
        var letters = text.Where(char.IsLetter).ToList();
        return letters.Count > 0 && letters.All(char.IsUpper) && !Regex.IsMatch(text, @"^[IVX/\s-]+$");
    }

    private static string TitleCase(string text)
    {
        var words = text.Split(' ');
        for (int i = 0; i < words.Length; i++)
        {
            string w = words[i];
            // (a coupler written with a stroke keeps its capitals whatever the divisions are called: «RP/P», «HW/P»)
            if (w.Length == 0 || w.Contains('/') || Regex.IsMatch(w, @"^[IVX]+$|^[IVX]+-(?:[IVX]+|P|PED)$")) continue;
            string lower = w.ToLower(CultureInfo.InvariantCulture);
            words[i] = i > 0 && Particles.Contains(lower) ? lower : char.ToUpper(lower[0], CultureInfo.InvariantCulture) + lower[1..];
        }
        return string.Join(' ', words);
    }
}
