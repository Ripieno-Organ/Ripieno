namespace Ripieno.Player.Engine.Layout;

public enum OrganLanguage { Italian, German, French, English, Dutch, Swedish }

/// <summary>What a keyboard is in the organ, whatever its name says it in.</summary>
public enum DivisionRole { Unknown, Pedal, Great, Swell, Positive, BackPositive, Upper, Breast, Solo, Echo }

/// <summary>
/// The title written above each division on the themed console, in the language the organ's
/// stops are named in: "HW" on an organ with Prinzipal and Gedackt is "Hauptwerk", on one with
/// Montre and Bourdon "Grand-Orgue". The main division (Great) is so recognisable at a glance.
/// </summary>
public static class DivisionTitle
{
    // Words found in stop names that belong to one language only (lower case, accents kept)
    private static readonly (OrganLanguage Language, string[] Words)[] StopWords =
    [
        (OrganLanguage.German, ["prinzipal", "gedackt", "oktav", "octav", "rohrflöte", "flöte", "mixtur", "trompete", "posaune", "subbass",
            "gemshorn", "quintadena", "nachthorn", "scharf", "zimbel", "fagott", "dulzian", "schalmei", "sifflöte", "nasat", "bordun",
            "hohlflöte", "spitzflöte", "krummhorn", "rauschpfeife", "waldflöte", "violonbass", "fach"]),
        (OrganLanguage.French, ["montre", "bourdon", "prestant", "doublette", "nazard", "tierce", "larigot", "cornet", "plein jeu",
            "fourniture", "cymbale", "trompette", "clairon", "cromorne", "voix humaine", "hautbois", "flûte", "basson", "bombarde",
            "gambe", "voix céleste", "soubasse", "quintaton", "chamade"]),
        (OrganLanguage.Italian, ["principale", "ottava", "decima", "quinta", "vigesima", "ripieno", "voce umana", "flauto", "tromba",
            "cornetto", "bordone", "contrabbasso", "fagotto", "nasardo", "tromboncini", "violoncello", "voce angelica", "duodecima",
            "terza", "cornamusa", "dulciana", "sesquialtera"]),
        (OrganLanguage.English, ["diapason", "fifteenth", "twelfth", "seventeenth", "mixture", "trumpet", "flute", "oboe", "clarinet",
            "cornopean", "harmonic", "open wood", "stopped", "tuba", "horn", "fourth", "sharp mixture", "contra"]),
        (OrganLanguage.Dutch, ["holpijp", "roerfluit", "octaaf", "mixtuur", "trompet", "woudfluit", "gedekt", "fluit", "scherp",
            "dulciaan", "sexquialter", "quintadeen", "baarpijp", "nachthoorn", "kromhoorn", "bazuin", "subbas", "vox humana"]),
        (OrganLanguage.Swedish, ["rörflöjt", "flöjt", "oktava", "kvinta", "spetsflöjt", "borduna", "basun", "rankett", "trumpet",
            "gedackt", "principal", "kvintadena", "scharf", "nasat", "dulcian", "sifflöjt", "täckflöjt"]),
    ];

    /// <summary>The language most stop names are written in; Italian when nothing gives it away.</summary>
    public static OrganLanguage DetectLanguage(IEnumerable<string> stopNames)
    {
        var scores = new Dictionary<OrganLanguage, int>();
        foreach (var raw in stopNames)
        {
            string name = raw.ToLowerInvariant();
            foreach (var (language, words) in StopWords)
                foreach (var word in words)
                    if (name.Contains(word, StringComparison.Ordinal))
                        scores[language] = scores.GetValueOrDefault(language) + (word.Length >= 7 ? 2 : 1);
        }
        return scores.Count == 0 ? OrganLanguage.Italian : scores.OrderByDescending(s => s.Value).First().Key;
    }

    // Name fragments (start of a word) or whole abbreviations that tell what a keyboard is
    private static readonly (DivisionRole Role, string[] Starts, string[] Codes)[] RoleWords =
    [
        (DivisionRole.Pedal, ["ped", "pédal"], ["p"]),
        (DivisionRole.BackPositive, ["rück", "ruck", "rugw", "rygg", "positif de dos", "positivo tergale", "chair"], ["rp", "rw", "rpos"]),
        (DivisionRole.Swell, ["schwell", "swell", "récit", "recit", "zwel", "sväll", "espress", "expressif"], ["sw", "rec", "exp"]),
        (DivisionRole.Upper, ["oberw", "ober", "boven", "överv", "superiore", "upper"], ["ow", "ob", "bw2"]),
        (DivisionRole.Breast, ["brust", "borst", "bröst", "petto", "poitrine"], ["bw", "br"]),
        (DivisionRole.Great, ["haupt", "grand", "great", "hoofd", "huvud", "principale", "grand'organo", "grande organo", "great organ"],
            ["hw", "go", "g.o.", "gt", "gr", "hv", "i"]),
        (DivisionRole.Positive, ["posit", "choir", "kronpos"], ["pos", "ch", "pw"]),
        (DivisionRole.Solo, ["solo"], []),
        (DivisionRole.Echo, ["echo", "écho", "eco", "eko"], []),
    ];

    public static DivisionRole Role(string manualName)
    {
        string name = manualName.Trim().ToLowerInvariant();
        string code = name.TrimEnd('.', ':');
        foreach (var (role, _, codes) in RoleWords)
            if (codes.Contains(code)) return role;
        var words = name.Split([' ', '-', '_', '/', '.'], StringSplitOptions.RemoveEmptyEntries);
        foreach (var (role, starts, _) in RoleWords)
            foreach (var start in starts)
                if (name.StartsWith(start, StringComparison.Ordinal) || words.Any(w => w.StartsWith(start, StringComparison.Ordinal)))
                    return role;
        return DivisionRole.Unknown;
    }

    private static readonly Dictionary<OrganLanguage, string[]> Names = new()
    {
        // Pedal, Great, Swell, Positive, BackPositive, Upper, Breast, Solo, Echo
        [OrganLanguage.Italian] = ["Pedale", "Grand'Organo", "Espressivo", "Positivo", "Positivo tergale", "Organo superiore", "Positivo di petto", "Solo", "Eco"],
        [OrganLanguage.German] = ["Pedal", "Hauptwerk", "Schwellwerk", "Positiv", "Rückpositiv", "Oberwerk", "Brustwerk", "Solo", "Echowerk"],
        [OrganLanguage.French] = ["Pédale", "Grand-Orgue", "Récit expressif", "Positif", "Positif de dos", "Bombarde", "Positif de poitrine", "Solo", "Écho"],
        [OrganLanguage.English] = ["Pedal", "Great", "Swell", "Choir", "Chair", "Upper Great", "Positive", "Solo", "Echo"],
        [OrganLanguage.Dutch] = ["Pedaal", "Hoofdwerk", "Zwelwerk", "Positief", "Rugwerk", "Bovenwerk", "Borstwerk", "Solo", "Echo"],
        [OrganLanguage.Swedish] = ["Pedal", "Huvudverk", "Svällverk", "Positiv", "Ryggpositiv", "Öververk", "Bröstverk", "Solo", "Eko"],
    };

    /// <summary>
    /// The division's title in <paramref name="language"/>. When the name does not say what the
    /// keyboard is, its place does: the first manual is the main one (Great), the others are
    /// "Manuale II", "III"...; without a place the keyboard keeps its own name.
    /// </summary>
    /// <param name="manualNumber">1 = first manual above the pedal; 0 = unknown.</param>
    public static string For(string manualName, OrganLanguage language, int manualNumber = 0)
    {
        var role = Role(manualName);
        if (role != DivisionRole.Unknown) return Names[language][(int)role - 1];
        if (manualNumber == 1) return Names[language][(int)DivisionRole.Great - 1];
        if (manualNumber < 2) return manualName.Trim();
        string roman = Roman(manualNumber);
        return language switch
        {
            OrganLanguage.German => roman + ". Manual",
            OrganLanguage.French => "Clavier " + roman,
            OrganLanguage.English => "Manual " + roman,
            OrganLanguage.Dutch => "Manuaal " + roman,
            OrganLanguage.Swedish => "Manual " + roman,
            _ => "Manuale " + roman,
        };
    }

    /// <summary>The number of a manual as organs write it.</summary>
    public static string Roman(int n) => n switch { 1 => "I", 2 => "II", 3 => "III", 4 => "IV", 5 => "V", 6 => "VI", 7 => "VII", _ => n.ToString(System.Globalization.CultureInfo.InvariantCulture) };

    /// <summary>Title of the drawstops that belong to no keyboard (couplers, tremulants, general controls).</summary>
    public static string General(OrganLanguage language) => language switch
    {
        OrganLanguage.German => "Koppeln und Spielhilfen",
        OrganLanguage.French => "Accouplements",
        OrganLanguage.English => "Couplers",
        OrganLanguage.Dutch => "Koppels",
        OrganLanguage.Swedish => "Kopplingar",
        _ => "Unioni e accessori",
    };
}
