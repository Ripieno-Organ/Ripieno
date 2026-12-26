using System.Text.RegularExpressions;

namespace Ripieno.Player.Engine.Liturgy;

/// <summary>
/// A plain registration for hymns when the organist has drawn nothing: the principal chorus at 8' (and the octave
/// at 4') on the hands, a quiet 16' or 8' flue on the pedal. Stops are recognised by name and footage, so it works on
/// any organ whatever the language of the stop names; nothing is chosen when no name fits.
/// </summary>
public static partial class HymnRegistration
{
    // Swedish spellings too («Oktava», «Gedakt», «Rörflöjt», «Subbas»: Bureå, 26 Dec 2026, where the flutes chosen for a canto drew the Principal)
    private static readonly string[] PrincipalWords = ["princip", "prinzip", "montre", "diapason", "prestant", "praestant", "ottava", "octave", "oktave", "oktava"];
    private static readonly string[] PedalWords = ["subbas", "bordon", "bourdon", "borduna", "basso", "contrabbass", "bass", "gedackt", "gedakt"];
    private static readonly string[] NotWanted =
    [
        "file", "rank", "fach", "ripieno", "mixtur", "cornet", "cimbal", "sesquialt", "tremol", "regal", "fagott", "tromba", "trompet", "trumpet",
        "oboe", "clarin", "voce umana", "vox", "celeste", "unda", "bombarde", "posaune", "schalmei", "zimbel", "terz", "quint", "nasat", "larigot", "noise",
    ];

    /// <summary>Indices (in <paramref name="names"/>) of the stops to draw on a manual: principal 8' and, when there is one, octave 4'.</summary>
    public static int[] ForManual(IReadOnlyList<string> names)
    {
        var chosen = new List<int>();
        int p8 = Find(names, PrincipalWords, 8, exclude: -1);
        if (p8 < 0) p8 = FindAny(names, 8);
        if (p8 >= 0) chosen.Add(p8);
        int p4 = Find(names, PrincipalWords, 4, exclude: p8);
        if (p4 >= 0 && p8 >= 0) chosen.Add(p4);
        return WithOtherHalves(names, chosen);
    }

    /// <summary>Index of the stop to draw on the pedal, -1 when none fits: a soft 16' bass, else a bass or flue at 8'.</summary>
    public static int ForPedal(IReadOnlyList<string> names)
    {
        int i = Find(names, PedalWords, 16, -1);
        if (i < 0) i = FindAny(names, 16);
        if (i < 0) i = Find(names, PedalWords, 8, -1);
        if (i < 0) i = FindAny(names, 8);
        return i;
    }

    private static readonly string[] FluteWords = ["flaut", "flöt", "flöjt", "flot", "flute", "flûte", "bordon", "bourdon", "borduna", "gedackt", "gedakt", "gedeckt", "copula", "cor de nuit", "nachthorn", "dulcian", "salicional"];
    private static readonly string[] MixtureWords = ["ripieno", "mixtur", "fourniture", "plein jeu", "plein-jeu", "mixture", "cimbal", "cymbal", "scharf", "decimanona", "vigesima", "xix", "xxii"];
    private static readonly string[] FifteenthWords = ["decimaquinta", "decima quinta", "quintadecima", "xv", "doublette", "superoctav", "superoktav"];

    /// <summary>
    /// A sound chosen for a hymn without naming stops (5 Nov 2026, user: a registration that works on every organ): Ripieno
    /// finds it on each organ by stop names and footages. Null in a canto = the automatic one (principal 8' and octave 4').
    /// </summary>
    public static int[] ForManual(IReadOnlyList<string> names, HymnSound sound)
    {
        var chosen = new List<int>();
        void Add(int i) { if (i >= 0 && !chosen.Contains(i)) chosen.Add(i); }
        switch (sound)
        {
            case HymnSound.Dolce:
                Add(FirstOf(Find(names, FluteWords, 8, -1), FindAny(names, 8)));
                break;
            case HymnSound.Flauti:
                Add(FirstOf(Find(names, FluteWords, 8, -1), FindAny(names, 8)));
                if (chosen.Count > 0) Add(Find(names, FluteWords, 4, -1));
                break;
            case HymnSound.Principale:
                Add(FirstOf(Find(names, PrincipalWords, 8, -1), FindAny(names, 8)));
                break;
            case HymnSound.PrincipaleOttava:
                foreach (int i in ForManual(names)) Add(i);
                break;
            case HymnSound.Ripieno:
                foreach (int i in ForManual(names)) Add(i);
                if (chosen.Count == 0) break;
                Add(FirstOf(Find(names, PrincipalWords, 2, -1), Named(names, FifteenthWords)));
                foreach (int i in AllNamed(names, MixtureWords)) Add(i);
                break;
        }
        return WithOtherHalves(names, chosen);
    }

    /// <summary>The pedal for a sound: a soft 16' for the quiet ones, with an 8' under the principals, 16' 8' 4' under the ripieno.</summary>
    public static int[] ForPedal(IReadOnlyList<string> names, HymnSound sound)
    {
        var chosen = new List<int>();
        void Add(int i) { if (i >= 0 && !chosen.Contains(i)) chosen.Add(i); }
        if (sound == HymnSound.Ripieno) Add(FirstOf(Find(names, PrincipalWords, 16, -1), Named(names, ["contrabbass", "violone", "kontrabass"])));
        if (chosen.Count == 0) Add(ForPedal(names));
        if (sound is HymnSound.Principale or HymnSound.PrincipaleOttava or HymnSound.Ripieno)
            Add(FirstOf(Find(names, PrincipalWords, 8, -1), Find(names, ["bass", "basso"], 8, -1)));
        if (sound == HymnSound.Ripieno) Add(Find(names, PrincipalWords, 4, -1));
        return chosen.ToArray();
    }

    private static int FirstOf(int a, int b) => a >= 0 ? a : b;

    private static int Named(IReadOnlyList<string> names, string[] words) => AllNamed(names, words).DefaultIfEmpty(-1).First();

    private static IEnumerable<int> AllNamed(IReadOnlyList<string> names, string[] words)
    {
        for (int i = 0; i < names.Count; i++)
        {
            string lower = names[i].ToLowerInvariant();
            if (IsNoiseName(names[i])) continue;
            if (words.Any(w => w.Length <= 4 ? Regex.IsMatch(lower, $@"\b{w}\b") : lower.Contains(w, StringComparison.Ordinal))) yield return i;
        }
    }

    /// <summary>The footage written in a stop name (16, 8, 4, 2), 0 when none; fractions like 2.2/3 and mixtures count as none.</summary>
    public static int Footage(string name)
    {
        if (IsExcluded(name)) return 0;
        var m = FootageRegex().Match(name);
        return m.Success ? int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
    }


    /// <summary>Stop and key noises that some sets carry as ordinary stops ("Stop attack noise P  Subbasso 16'", "Key action Manual 1 Attack").</summary>
    public static bool IsNoiseName(string name) => Ripieno.Core.Models.Go.GoNoise.SaysNoise(name);

    /// <summary>
    /// A stop a registration found by names may draw: not a noise of the set (marked so, or by its name), not an effect, and
    /// one a hand can reach - directly, or through the switches of its knob. The one owner of that (25 Dec 2026): the cantos,
    /// the phone app and «Registrazioni pronte» ask it here.
    /// </summary>
    public static bool Playable(Model.StopControl stop) => !stop.IsNoise && stop.IsReachable && !stop.IsForEffects && !IsNoiseName(stop.Name);

    private static bool IsExcluded(string name) => NotWanted.Any(bad => name.Contains(bad, StringComparison.OrdinalIgnoreCase));

    /// <summary>True when the stops of a manual have a principal at 8': the manual an organist plays a hymn on.</summary>
    public static bool HasPrincipal8(IReadOnlyList<string> names) => Find(names, PrincipalWords, 8, -1) >= 0;

    private static int Find(IReadOnlyList<string> names, string[] words, int footage, int exclude)
    {
        for (int i = 0; i < names.Count; i++)
        {
            if (i == exclude) continue;
            if (IsExcluded(names[i]) || IsBassHalf(names[i])) continue;
            string lower = names[i].ToLowerInvariant();
            if (!words.Any(w => lower.Contains(w, StringComparison.Ordinal))) continue;
            // "Ottava" alone carries its footage in the name ("Ottava 4"); "Principale" without a number is the 8'
            int f = Footage(names[i]);
            if (f == footage || (f == 0 && footage == 8 && lower.Contains("princip", StringComparison.Ordinal))) return i;
        }
        return -1;
    }

    private static int FindAny(IReadOnlyList<string> names, int footage)
    {
        for (int i = 0; i < names.Count; i++)
            if (Footage(names[i]) == footage && !IsBassHalf(names[i])) return i;
        return -1;
    }

    /// <summary>
    /// The bass half of a divided stop («Principal 8' Bas», «PRINCIPAL 8 fot Bass»): silent above the middle of the keyboard,
    /// so never the one stop a hymn or the level's yardstick plays (Jukkasjärvi, Kalvträsk, 11 Dec 2026). The word comes
    /// after the footage; a pedal «Octavbass 8» or «Subbass 16» is not one.
    /// </summary>
    public static bool IsBassHalf(string name) => BassHalfRegex().IsMatch(name);

    [GeneratedRegex(@"\d.*\b(bas|bass|basse|bassi|basso)\b", RegexOptions.IgnoreCase)]
    private static partial Regex BassHalfRegex();

    /// <summary>
    /// The chosen stops with the other half of each one divided in two («Gedackt 8' B» and «Gedackt 8' D», Bureå funeral
    /// chapel, 23 Dec 2026): with one half alone the bass or the treble of the keyboard would be silent. The two halves have
    /// the same footage and begin alike (that set writes «Gedakt» for one and «Gedackt» for the other).
    /// </summary>
    private static int[] WithOtherHalves(IReadOnlyList<string> names, List<int> chosen)
    {
        foreach (int i in chosen.ToArray())
        {
            var half = HalfRegex().Match(names[i]);
            if (!half.Success) continue;
            for (int k = 0; k < names.Count; k++)
            {
                var other = HalfRegex().Match(names[k]);
                if (!other.Success || IsBass(other) == IsBass(half) || other.Groups[2].Value != half.Groups[2].Value
                    || !string.Equals(Start(other), Start(half), StringComparison.OrdinalIgnoreCase)) continue;
                if (!chosen.Contains(k)) chosen.Add(k);
                break;
            }
        }
        return chosen.ToArray();
        static string Start(Match m) => m.Groups[1].Value[..Math.Min(3, m.Groups[1].Value.Length)];
        static bool IsBass(Match m) => m.Groups[3].Value.StartsWith("b", StringComparison.OrdinalIgnoreCase);
    }

    // Name, footage, half: "Rörflöjt 4' B" (Bas) and "Rörflöjt 4' D" (Diskant); written out too, "Bourdon 8' basse" and
    // "Bourdon 8' dessus" (Pibrac, 25 Dec 2026: the soft ready-made memory drew the treble half alone)
    [GeneratedRegex(@"^(\D+)(\d.*?)\s+(B|D|bas|bass|basse|bassi|basso|dessus|diskant|discant|treble|soprani|soprano)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex HalfRegex();

    // Whole-number footage not followed by a fraction or a decimal: "Principale 8", "Flauto 4'", not "Quinta 2.2/3" or "Terza 1.3/5"
    [GeneratedRegex(@"(?<![\d./])(32|16|8|4|2)(?![\d./]|\s*file)")]
    private static partial Regex FootageRegex();
}

/// <summary>A hymn sound named in a canto, found on any organ (HymnRegistration.ForManual / ForPedal).</summary>
public enum HymnSound { Dolce, Flauti, Principale, PrincipaleOttava, Ripieno }
