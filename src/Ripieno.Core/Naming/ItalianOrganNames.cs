using System.Text;
using System.Text.RegularExpressions;

namespace Ripieno.Core.Naming;

/// <summary>Outcome of translating one name into Italian organ nomenclature.</summary>
/// <param name="Text">The proposed Italian name (the original when nothing was recognised).</param>
/// <param name="IsComplete">False when at least one word had no known Italian equivalent.</param>
/// <param name="UnknownWords">The words that were left as they were.</param>
public readonly record struct TranslatedName(string Text, bool IsComplete, IReadOnlyList<string> UnknownWords)
{
    public bool Changed(string original) => !string.Equals(Text, original, StringComparison.Ordinal);
}

/// <summary>
/// Translates English, German and French stop, division and coupler names into the Italian
/// organ tradition. Pitch marks (8', 2 2/3, IV, ft) are carried over untouched, and anything
/// the vocabulary does not know is left alone and reported, never guessed.
/// </summary>
public static class ItalianOrganNames
{
    // Multi-word terms first: they are matched before the single words they contain.
    private static readonly Dictionary<string, string> Phrases = new(StringComparer.OrdinalIgnoreCase)
    {
        // --- foundations
        ["open diapason"] = "Principale",
        ["stopped diapason"] = "Bordone",
        ["violin diapason"] = "Principale violino",
        ["double open diapason"] = "Principale grave",
        ["geigen principal"] = "Principale violino",
        ["harmonic flute"] = "Flauto armonico",
        ["flute harmonique"] = "Flauto armonico",
        ["flute a cheminee"] = "Flauto a camino",
        ["flûte harmonique"] = "Flauto armonico",
        ["flûte à cheminée"] = "Flauto a camino",
        ["chimney flute"] = "Flauto a camino",
        ["rohr flute"] = "Flauto a camino",
        ["stopped flute"] = "Flauto tappato",
        ["open flute"] = "Flauto aperto",
        ["wald flute"] = "Flauto silvestre",
        ["night horn"] = "Corno notturno",
        ["block flute"] = "Flauto a becco",
        ["spitz flute"] = "Flauto conico",
        ["bass flute"] = "Flauto basso",
        ["double bass"] = "Contrabbasso",
        ["open bass"] = "Contrabbasso",
        ["open wood"] = "Contrabbasso",
        ["contra bass"] = "Contrabbasso",
        ["principal bass"] = "Principale basso",
        ["octave bass"] = "Ottava bassa",
        ["sub bass"] = "Subbasso",
        ["violone bass"] = "Violone",
        // --- strings and celestes
        ["viola da gamba"] = "Viola da gamba",
        ["viole de gambe"] = "Viola da gamba",
        ["viol d'orchestre"] = "Viola d'orchestra",
        ["voix celeste"] = "Voce celeste",
        ["voix céleste"] = "Voce celeste",
        ["vox coelestis"] = "Voce celeste",
        ["unda maris"] = "Unda maris",
        ["flauto dolce"] = "Flauto dolce",
        // --- mixtures
        ["plein jeu"] = "Ripieno",
        ["full mixture"] = "Ripieno",
        ["sharp mixture"] = "Ripieno acuto",
        ["grand cornet"] = "Cornetto grande",
        // --- reeds
        ["vox humana"] = "Voce umana",
        ["voix humaine"] = "Voce umana",
        ["menschliche stimme"] = "Voce umana",
        ["french horn"] = "Corno francese",
        ["english horn"] = "Corno inglese",
        ["cor anglais"] = "Corno inglese",
        ["basset horn"] = "Corno di bassetto",
        ["trompette harmonique"] = "Tromba armonica",
        ["trumpet harmonic"] = "Tromba armonica",
        ["double trumpet"] = "Tromba grave",
        ["contra fagotto"] = "Controfagotto",
        ["contra posaune"] = "Controtrombone",
        ["contra trombone"] = "Controtrombone",
        // --- divisions
        ["grand orgue"] = "Grand'Organo",
        ["great organ"] = "Grand'Organo",
        ["swell organ"] = "Espressivo",
        ["choir organ"] = "Positivo",
        ["solo organ"] = "Solo",
        ["echo organ"] = "Eco",
        ["pedal organ"] = "Pedale",
        ["positif de dos"] = "Positivo tergale",
        // --- couplers and accessories
        ["unison off"] = "Unisono escluso",
        ["sub octave"] = "Ottava grave",
        ["super octave"] = "Ottava acuta",
        ["octave grave"] = "Ottava grave",
        ["general cancel"] = "Annullatore generale",
        ["twenty second"] = "Vigesimaseconda",
        ["tutti"] = "Tutti",
    };

    private static readonly Dictionary<string, string> Words = new(StringComparer.OrdinalIgnoreCase)
    {
        // --- principals
        ["principal"] = "Principale",
        ["principale"] = "Principale",
        ["prinzipal"] = "Principale",
        ["diapason"] = "Principale",
        ["montre"] = "Principale",
        ["prestant"] = "Ottava",
        ["octave"] = "Ottava",
        ["oktave"] = "Ottava",
        ["oktav"] = "Ottava",
        ["ottava"] = "Ottava",
        ["doublette"] = "Decimaquinta",
        ["fifteenth"] = "Decimaquinta",
        ["twelfth"] = "Duodecima",
        ["nineteenth"] = "Decimanona",
        ["quint"] = "Quinta",
        ["quinte"] = "Quinta",
        ["quinta"] = "Quinta",
        ["tierce"] = "Decimasettima",
        ["terz"] = "Decimasettima",
        ["third"] = "Decimasettima",
        ["nazard"] = "Nasardo",
        ["nasard"] = "Nasardo",
        ["nasat"] = "Nasardo",
        ["larigot"] = "Decimanona",
        ["sesquialtera"] = "Sesquialtera",
        ["cornet"] = "Cornetto",
        ["kornett"] = "Cornetto",
        ["cornopean"] = "Tromba",
        ["twentysecond"] = "Vigesimaseconda",
        ["superoctave"] = "Decimaquinta",
        ["mixture"] = "Ripieno",
        ["mixtur"] = "Ripieno",
        ["fourniture"] = "Ripieno",
        ["ripieno"] = "Ripieno",
        ["cymbale"] = "Ripieno",
        ["cymbal"] = "Ripieno",
        ["zimbel"] = "Ripieno",
        ["scharff"] = "Ripieno acuto",
        ["scharf"] = "Ripieno acuto",
        // --- flutes
        ["flute"] = "Flauto",
        ["flûte"] = "Flauto",
        ["flauto"] = "Flauto",
        ["flöte"] = "Flauto",
        ["floete"] = "Flauto",
        ["bourdon"] = "Bordone",
        ["bordone"] = "Bordone",
        ["gedackt"] = "Bordone",
        ["gedeckt"] = "Bordone",
        ["subbass"] = "Subbasso",
        ["soubasse"] = "Subbasso",
        ["untersatz"] = "Subbasso",
        ["rohrflöte"] = "Flauto a camino",
        ["rohrfloete"] = "Flauto a camino",
        ["hohlflöte"] = "Flauto",
        ["hohlfloete"] = "Flauto",
        ["waldflöte"] = "Flauto silvestre",
        ["waldfloete"] = "Flauto silvestre",
        ["spitzflöte"] = "Flauto conico",
        ["spitzfloete"] = "Flauto conico",
        ["blockflöte"] = "Flauto a becco",
        ["blockfloete"] = "Flauto a becco",
        ["querflöte"] = "Flauto traverso",
        ["traversflöte"] = "Flauto traverso",
        ["piccolo"] = "Ottavino",
        ["tibia"] = "Tibia",
        ["quintaton"] = "Quintadena",
        ["quintadena"] = "Quintadena",
        ["nachthorn"] = "Corno notturno",
        // --- strings
        ["salicional"] = "Salicionale",
        ["salizional"] = "Salicionale",
        ["salicionale"] = "Salicionale",
        ["gamba"] = "Gamba",
        ["viola"] = "Viola",
        ["viole"] = "Viola",
        ["violin"] = "Violino",
        ["violine"] = "Violino",
        ["violoncello"] = "Violoncello",
        ["cello"] = "Violoncello",
        ["violone"] = "Violone",
        ["dulciana"] = "Dulciana",
        ["dolce"] = "Dolce",
        ["aeoline"] = "Eolina",
        ["äoline"] = "Eolina",
        ["celeste"] = "Celeste",
        ["céleste"] = "Celeste",
        ["schwebung"] = "Voce celeste",
        // --- reeds
        ["trumpet"] = "Tromba",
        ["trompete"] = "Tromba",
        ["trompette"] = "Tromba",
        ["tromba"] = "Tromba",
        ["clarion"] = "Chiarina",
        ["clairon"] = "Chiarina",
        ["trombone"] = "Trombone",
        ["posaune"] = "Trombone",
        ["bombarde"] = "Bombarda",
        ["bombardon"] = "Bombarda",
        ["ophicleide"] = "Oficleide",
        ["tuba"] = "Tuba",
        ["oboe"] = "Oboe",
        ["hautbois"] = "Oboe",
        ["bassoon"] = "Fagotto",
        ["fagott"] = "Fagotto",
        ["fagotto"] = "Fagotto",
        ["basson"] = "Fagotto",
        ["clarinet"] = "Clarinetto",
        ["klarinette"] = "Clarinetto",
        ["clarinette"] = "Clarinetto",
        ["cromorne"] = "Cromorno",
        ["krummhorn"] = "Cromorno",
        ["krumhorn"] = "Cromorno",
        ["schalmei"] = "Ciaramella",
        ["chalumeau"] = "Ciaramella",
        ["regal"] = "Regale",
        ["dulzian"] = "Dolciana",
        ["voce"] = "Voce",
        ["umana"] = "Umana",
        // --- divisions and keyboards
        ["great"] = "Grand'Organo",
        ["hauptwerk"] = "Grand'Organo",
        ["swell"] = "Espressivo",
        ["schwellwerk"] = "Espressivo",
        ["recit"] = "Espressivo",
        ["récit"] = "Espressivo",
        ["choir"] = "Positivo",
        ["positiv"] = "Positivo",
        ["positif"] = "Positivo",
        ["rückpositiv"] = "Positivo tergale",
        ["ruckpositiv"] = "Positivo tergale",
        ["brustwerk"] = "Organo di petto",
        ["oberwerk"] = "Organo superiore",
        ["solo"] = "Solo",
        ["echo"] = "Eco",
        ["pedal"] = "Pedale",
        ["pedale"] = "Pedale",
        ["pédale"] = "Pedale",
        ["manual"] = "Manuale",
        ["keyboard"] = "Tastiera",
        // --- accessories
        ["tremulant"] = "Tremolo",
        ["tremolo"] = "Tremolo",
        ["tremblant"] = "Tremolo",
        ["coupler"] = "Unione",
        ["blower"] = "Elettroventilatore",
        ["bells"] = "Campane",
        ["chimes"] = "Campane",
        ["zimbelstern"] = "Stella di campanelli",
        ["drum"] = "Tamburo",
        ["crescendo"] = "Crescendo",
        // --- qualifiers
        ["bass"] = "Basso",
        ["treble"] = "Soprano",
        ["double"] = "Grave",
        ["contra"] = "Contro",
        ["grand"] = "Grande",
        ["gross"] = "Grande",
        ["klein"] = "Piccolo",
        ["major"] = "Maggiore",
        ["minor"] = "Minore",
        ["harmonic"] = "Armonico",
        ["harmonique"] = "Armonico",
        ["open"] = "Aperto",
        ["stopped"] = "Tappato",
        ["off"] = "Escluso",
        ["sub"] = "Grave",
        ["super"] = "Acuto",
        ["and"] = "e",
    };


    /// <summary>
    /// Ranks an Italian organ names after the interval they sound, not after the foreign word:
    /// a Quint 2 2/3 is a Duodecima, a Tierce 1 3/5 a Decimasettima. Keyed by (term, footage).
    /// </summary>
    private static readonly Dictionary<(string Term, string Footage), string> ByFootage = new()
    {
        [("octave", "4")] = "Ottava",
        [("octave", "2")] = "Decimaquinta",
        [("octave", "1")] = "Vigesimaseconda",
        [("prestant", "4")] = "Ottava",
        [("prestant", "2")] = "Decimaquinta",
        [("doublette", "2")] = "Decimaquinta",
        [("superoctave", "2")] = "Decimaquinta",
        [("super octave", "2")] = "Decimaquinta",
        [("quint", "10 2/3")] = "Quinta",
        [("quint", "5 1/3")] = "Quinta",
        [("quint", "2 2/3")] = "Duodecima",
        [("quint", "1 1/3")] = "Decimanona",
        [("quinte", "2 2/3")] = "Duodecima",
        [("quinte", "1 1/3")] = "Decimanona",
        [("quinta", "2 2/3")] = "Duodecima",
        [("quinta", "1 1/3")] = "Decimanona",
        [("tierce", "1 3/5")] = "Decimasettima",
        [("tierce", "3 1/5")] = "Decima",
        [("terz", "1 3/5")] = "Decimasettima",
        [("third", "1 3/5")] = "Decimasettima",
        [("larigot", "1 1/3")] = "Decimanona",
    };

    /// <summary>The footage written in a name ("2 2/3", "8", "1 3/5"), or null when there is none.</summary>
    private static string? FindFootage(string name)
    {
        var match = FootagePattern.Match(name);
        if (!match.Success) return null;
        string whole = match.Groups["whole"].Value;
        string fraction = match.Groups["fraction"].Value;
        return fraction.Length == 0 ? whole : $"{whole} {fraction}";
    }

    private static readonly Regex FootagePattern = new(
        @"(?<![\d/])(?<whole>\d{1,2})(\s*[.,]\s*|\s+)?(?<fraction>\d/\d)?\s*(['´ft]|$|\s)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Words that carry no meaning of their own and never count as untranslated.</summary>
    private static readonly HashSet<string> Ignorable = new(StringComparer.OrdinalIgnoreCase)
    { "the", "de", "du", "di", "da", "der", "die", "das", "von", "&", "-", "/", "+" };

    private static readonly Regex PitchToken = new(
        @"^(\d+([ ,.]\d+)?(\s*\d+/\d+)?'?|\d+/\d+'?|\d+'|[IVXLC]+|ft\.?|'|´|″)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex CouplerPattern = new(
        @"^(?<from>.+?)\s+(to|an|au|à|\+)\s+(?<to>.+)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Translates a stop, rank, division, coupler or tremulant name.</summary>
    public static TranslatedName Translate(string? name)
    {
        string original = (name ?? string.Empty).Trim();
        if (original.Length == 0) return new TranslatedName(string.Empty, true, Array.Empty<string>());

        // "Swell to Great" and friends become a proper Italian coupler name.
        var coupler = CouplerPattern.Match(original);
        if (coupler.Success)
        {
            var from = Translate(coupler.Groups["from"].Value);
            var to = Translate(coupler.Groups["to"].Value);
            var unknown = from.UnknownWords.Concat(to.UnknownWords).ToList();
            return new TranslatedName(
                $"Unione {from.Text}-{to.Text}",
                from.IsComplete && to.IsComplete,
                unknown);
        }

        string? footage = FindFootage(original);
        var parts = SplitKeepingSeparators(original);
        var result = new StringBuilder();
        var unknownWords = new List<string>();
        bool firstWordDone = false;

        for (int i = 0; i < parts.Count; i++)
        {
            var part = parts[i];
            if (part.IsSeparator)
            {
                result.Append(part.Text);
                continue;
            }

            // Pitch marks, roman numerals and digits pass through untouched.
            if (PitchToken.IsMatch(part.Text))
            {
                result.Append(part.Text);
                continue;
            }

            int phraseLength = MatchPhrase(parts, i, out string? phrase, out string? phraseKey);
            if (phrase != null)
            {
                result.Append(Case(ByInterval(phraseKey!, footage) ?? phrase, firstWordDone));
                firstWordDone = true;
                i += phraseLength - 1; // the phrase consumed these parts, separators included
                continue;
            }

            if (Words.TryGetValue(part.Text, out string? word))
            {
                result.Append(Case(ByInterval(part.Text, footage) ?? word, firstWordDone));
                firstWordDone = true;
                continue;
            }

            result.Append(part.Text);
            if (!Ignorable.Contains(part.Text) && part.Text.Any(char.IsLetter))
                unknownWords.Add(part.Text);
            firstWordDone = true;
        }

        string text = Regex.Replace(result.ToString(), @"\s{2,}", " ").Trim();
        return new TranslatedName(text, unknownWords.Count == 0, unknownWords);
    }

    /// <summary>The Italian name a rank takes from its interval, when the footage says so.</summary>
    private static string? ByInterval(string term, string? footage)
        => footage != null && ByFootage.TryGetValue((term.ToLowerInvariant(), footage), out string? name) ? name : null;

    /// <summary>Matches the longest known phrase starting at <paramref name="index"/>.</summary>
    private static int MatchPhrase(IReadOnlyList<NamePart> parts, int index, out string? translation, out string? key)
    {
        translation = null;
        key = null;
        var words = new List<string>();
        int consumed = 0;

        for (int i = index; i < parts.Count && words.Count < 4; i++)
        {
            if (parts[i].IsSeparator) continue;
            words.Add(parts[i].Text);
            string candidate = string.Join(' ', words);
            if (Phrases.TryGetValue(candidate, out string? found))
            {
                translation = found;
                key = candidate;
                consumed = i - index + 1;
            }
        }
        return consumed;
    }

    /// <summary>Only the first translated word keeps its capital, the rest go lower case.</summary>
    private static string Case(string value, bool alreadyStarted)
    {
        if (!alreadyStarted) return value;
        // Proper names such as "Grand'Organo" or "Unda maris" keep their own capitals.
        return value.Length > 1 && value.Skip(1).Any(char.IsUpper) ? value : char.ToLowerInvariant(value[0]) + value[1..];
    }

    /// <summary>Punctuation that separates words but must survive the translation.</summary>
    private static readonly HashSet<char> Separators = new() { '(', ')', ',', ';', ':', '/', '\\', '|' };

    private readonly record struct NamePart(string Text, bool IsSeparator);

    /// <summary>Splits into words and separators so spacing and punctuation survive.</summary>
    private static List<NamePart> SplitKeepingSeparators(string value)
    {
        var parts = new List<NamePart>();
        var buffer = new StringBuilder();
        bool bufferIsSeparator = false;

        foreach (char c in value)
        {
            bool isSeparator = char.IsWhiteSpace(c) || Separators.Contains(c);
            if (buffer.Length > 0 && isSeparator != bufferIsSeparator)
            {
                parts.Add(new NamePart(buffer.ToString(), bufferIsSeparator));
                buffer.Clear();
            }
            bufferIsSeparator = isSeparator;
            buffer.Append(c);
        }
        if (buffer.Length > 0) parts.Add(new NamePart(buffer.ToString(), bufferIsSeparator));
        return parts;
    }
}
