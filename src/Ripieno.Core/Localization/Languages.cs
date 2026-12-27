using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ripieno;

/// <summary>
/// One language, as its file gives it: the texts by their Italian (or, for <see cref="L.Pick"/>, English) text, and what
/// the program must know about the language itself, in the keys that start with «@». What a file leaves out is taken from English.
/// </summary>
public sealed record LanguageInfo(
    string Code, string Name, CultureInfo Culture, string Flag, string Subtitle, string Choose,
    string SwitchTitle, string SwitchText, string Restart, string Later, int MiddleC, IReadOnlyDictionary<string, string> Texts);

/// <summary>
/// The library of languages (27 Dec 2026, user: «una libreria di lingue senza andare a modificare sempre il codice»): one
/// file per language, <c>hu.json</c>, and nothing in the code knows which ones there are. The files of
/// <c>src/Ripieno.Core/Localization</c> travel inside the program; those in the <see cref="Folder"/> beside it are read
/// first, so a new or corrected translation is tried without building anything. How to write one: Lingue\LEGGIMI.txt.
/// </summary>
public static partial class Languages
{
    private const string Prefix = "Ripieno.Core.Localization.", Suffix = ".json";
    private static readonly ConcurrentDictionary<string, LanguageInfo?> Read = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, string> Broken = new(StringComparer.Ordinal);

    /// <summary>The folder of the loose files, beside the program.</summary>
    public static string Folder => Path.Combine(AppContext.BaseDirectory, "Lingue");

    /// <summary>Every language there is: Italian and English first, the others by their name.</summary>
    public static IReadOnlyList<LanguageInfo> All =>
        [.. Codes(Folder).Select(Find).OfType<LanguageInfo>()
            .OrderBy(l => l.Code switch { L.Italian => 0, L.English => 1, _ => 2 }).ThenBy(l => l.Name, StringComparer.InvariantCultureIgnoreCase)];

    /// <summary>The loose files that could not be read, with the reason: shown under the languages, for who is writing one.</summary>
    public static IReadOnlyList<string> Faults => [.. Broken.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + ": " + p.Value)];

    /// <summary>The language of a code («hu»), null when there is none.</summary>
    public static LanguageInfo? Find(string? code) => code == null ? null : Read.GetOrAdd(code, c => Load(c, Folder));

    /// <summary>The language of the computer when Ripieno speaks it, else English: the one lit at the first start.</summary>
    public static string OfSystem(CultureInfo system) => (Find(system.Name) ?? Find(system.TwoLetterISOLanguageName))?.Code ?? L.English;

    /// <summary>The codes of the languages shipped inside the program and of those in a folder.</summary>
    public static IReadOnlyList<string> Codes(string folder)
    {
        var shipped = Assembly.GetExecutingAssembly().GetManifestResourceNames()
            .Where(n => n.StartsWith(Prefix, StringComparison.Ordinal) && n.EndsWith(Suffix, StringComparison.Ordinal))
            .Select(n => n[Prefix.Length..^Suffix.Length]);
        IEnumerable<string> loose = [];
        try
        {
            if (Directory.Exists(folder)) loose = Directory.GetFiles(folder, "*" + Suffix).Select(f => Path.GetFileNameWithoutExtension(f)!);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }   // the shipped ones are enough
        return [.. shipped.Concat(loose).Where(c => CodeForm().IsMatch(c)).Distinct(StringComparer.Ordinal)];
    }

    /// <summary>One language: the loose file when it is there and can be read, else the one inside the program.</summary>
    public static LanguageInfo? Load(string code, string folder)
    {
        if (!CodeForm().IsMatch(code)) return null;   // it comes from the settings file too: never a path
        string file = Path.Combine(folder, code + Suffix);
        try
        {
            if (File.Exists(file))
            {
                using var loose = File.OpenRead(file);
                return Info(code, Parse(loose));
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // counted from 1, as every text editor does
            Broken[Path.GetFileName(file)] = ex is JsonException { LineNumber: long line } ? $"line {line + 1}. {ex.Message.Split(" Path: ")[0]}" : ex.Message;
        }
        using Stream? shipped = Assembly.GetExecutingAssembly().GetManifestResourceStream(Prefix + code + Suffix);
        return shipped == null ? null : Info(code, Parse(shipped));
    }

    private static Dictionary<string, string> Parse(Stream stream)
    {
        var map = JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? [];
        return new Dictionary<string, string>(map.Where(p => !string.IsNullOrEmpty(p.Value)), StringComparer.Ordinal);
    }

    private static LanguageInfo Info(string code, Dictionary<string, string> map)
    {
        // Taken out of the texts: no caption of the program can ever be one of these
        string? Own(string key) => map.Remove(key, out string? value) ? value : null;
        var english = code == L.English ? null : Find(L.English);
        string name = Own("@name") ?? code;
        return new LanguageInfo(code, name, CultureOf(Own("@culture") ?? code), Own("@flag") ?? "",
            Own("@subtitle") ?? english?.Subtitle ?? "", Own("@choose") ?? "",
            Own("@switch.title") ?? "Language: " + name, Own("@switch.text") ?? $"Ripieno will speak {name} from the next start.",
            Own("@switch.now") ?? english?.Restart ?? "", Own("@switch.later") ?? english?.Later ?? "",
            int.TryParse(Own("@middleC"), out int octave) ? octave : 4, map);
    }

    private static CultureInfo CultureOf(string name)
    {
        try { return CultureInfo.GetCultureInfo(name); }
        catch (CultureNotFoundException) { return CultureInfo.GetCultureInfo("en-GB"); }
    }

    [GeneratedRegex("^[a-z]{2,3}(-[A-Za-z0-9]{2,8})*$")]
    private static partial Regex CodeForm();
}
