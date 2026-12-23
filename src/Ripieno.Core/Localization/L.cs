using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace Ripieno;

/// <summary>
/// Ripieno's two languages (12 Nov 2026, user: Italian by default, English chosen at the first start or in the settings).
/// The Italian text written in the code IS the key: <c>L.T("Torna all'organo")</c> gives it back unchanged in Italian and
/// its translation from en.json in English. A text with no translation stays Italian (never empty, never a key name).
/// Texts with values use <c>L.F("Carico {0} di {1}", a, b)</c>: the placeholders are the same in both languages, so the
/// translation can move them around. The language is chosen once at start; changing it applies at the next start.
/// </summary>
public static class L
{
    public const string Italian = "it";
    public const string English = "en";

    private static Dictionary<string, string> _english = new(StringComparer.Ordinal);

    /// <summary>"it" or "en".</summary>
    public static string Language { get; private set; } = Italian;

    public static bool IsEnglish => Language == English;

    /// <summary>
    /// How numbers are written in the current language (13 Nov 2026: English showed «1,5 beats» on an Italian Windows):
    /// decimal point in English, comma in Italian, whatever Windows is set to.
    /// </summary>
    public static CultureInfo Culture => CultureInfo.GetCultureInfo(IsEnglish ? "en-GB" : "it-IT");

    /// <summary>Sets the language for this run; English loads the dictionary embedded in Ripieno.Core.</summary>
    public static void Use(string? language)
    {
        Language = language == English ? English : Italian;
        _english = IsEnglish ? LoadEnglish() : new(StringComparer.Ordinal);
        // .NET's own messages (exceptions shown to the user) follow the chosen language, not the one of Windows (14 Nov 2026)
        var ui = CultureInfo.GetCultureInfo(IsEnglish ? "en-GB" : "it-IT");
        CultureInfo.DefaultThreadCurrentUICulture = ui;
        CultureInfo.CurrentUICulture = ui;
    }

    /// <summary>The text in the current language.</summary>
    public static string T(string italian) =>
        IsEnglish && _english.TryGetValue(italian, out string? english) ? english : italian;

    /// <summary>The text with its values, in the current language: placeholders {0}, {1:0.0} as in string.Format.</summary>
    public static string F(string italian, params object?[] args)
    {
        string format = T(italian);
        try
        {
            return string.Format(Culture, format, args);
        }
        catch (FormatException)
        {
            // A translation with broken placeholders must not crash a page: fall back to the Italian text
            return string.Format(Culture, italian, args);
        }
    }

    /// <summary>
    /// A name that may carry a number at its end, in the current language: «Strofa 2» -> "Verse 2", «Coda 1» -> "Coda 1".
    /// The whole name is looked up first; then the name without its number. A name with no translation stays as it is
    /// (a section named by the user).
    /// </summary>
    public static string Numbered(string italian) => IsEnglish ? Numbered(italian, _english) : italian;

    /// <summary><see cref="Numbered(string)"/> with the given dictionary (the tests, which never switch the language).</summary>
    public static string Numbered(string italian, IReadOnlyDictionary<string, string> english)
    {
        if (english.TryGetValue(italian, out string? whole)) return whole;
        int space = italian.LastIndexOf(' ');
        if (space <= 0 || space == italian.Length - 1 || !italian[(space + 1)..].All(char.IsAsciiDigit)) return italian;
        return english.TryGetValue(italian[..space], out string? head) ? head + italian[space..] : italian;
    }

    /// <summary>Picks the text written for each language (for the few texts that are not a translation, like a subtitle).</summary>
    public static string Pick(string italian, string english) => IsEnglish ? english : italian;

    /// <summary>True when the text has an English translation (the screen translator uses it to leave other texts alone).</summary>
    public static bool TryTranslate(string italian, out string translated)
    {
        translated = italian;
        if (!IsEnglish || !_english.TryGetValue(italian, out string? english)) return false;
        translated = english;
        return true;
    }

    /// <summary>The whole dictionary, for the tests.</summary>
    public static IReadOnlyDictionary<string, string> EnglishDictionary() => LoadEnglish();

    private static Dictionary<string, string> LoadEnglish()
    {
        using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Ripieno.Core.Localization.en.json");
        if (stream == null) return new(StringComparer.Ordinal);
        var map = JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? [];
        return new Dictionary<string, string>(map.Where(p => !string.IsNullOrEmpty(p.Value)), StringComparer.Ordinal);
    }
}
