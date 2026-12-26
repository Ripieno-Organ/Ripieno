using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ripieno.Player.Tests;

/// <summary>
/// Ripieno in English (12 Nov 2026): every Italian text the program shows has its translation in
/// src/Ripieno.Core/Localization/en.json. The texts are the literals in L.T(...) / L.F(...) in the code and the plain
/// captions written in the XAML (Text, Content, ToolTip, Header, Title). When one is missing the test fails and writes
/// the missing ones to %TEMP%\ripieno-missing-en.json, ready to be translated and merged.
/// </summary>
public class LocalizationTests
{
    [Fact]
    public void EveryItalianTextHasAnEnglishTranslation()
    {
        var english = L.EnglishDictionary();
        var missing = LocalizationKeys.All(RepoRoot()).Where(k => !english.ContainsKey(k)).Distinct().OrderBy(k => k, StringComparer.Ordinal).ToList();
        if (missing.Count > 0)
        {
            string dump = Path.Combine(Path.GetTempPath(), "ripieno-missing-en.json");
            File.WriteAllText(dump, JsonSerializer.Serialize(missing.ToDictionary(k => k, _ => ""),
                new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }), new UTF8Encoding(false));
        }
        Assert.True(missing.Count == 0, $"{missing.Count} testi senza traduzione inglese (elenco in %TEMP%\\ripieno-missing-en.json), per esempio:\n"
            + string.Join("\n", missing.Take(15)));
    }

    [Fact]
    public void TranslationsKeepThePlaceholders()
    {
        var wrong = L.EnglishDictionary()
            .Where(p => !Placeholders(p.Key).SetEquals(Placeholders(p.Value)))
            .Select(p => p.Key + "  ->  " + p.Value).ToList();
        Assert.True(wrong.Count == 0, "Segnaposto diversi tra italiano e inglese:\n" + string.Join("\n", wrong.Take(15)));
    }

    [Fact]
    public void HungarianKeepsThePlaceholdersAndIsEmbedded()
    {
        // A text missing from hu.json is no error: it shows in English (L.Use), so a new text needs only its English
        var hungarian = L.HungarianDictionary();
        Assert.Equal("Beállítások", hungarian["Impostazioni"]);
        Assert.Equal("Bezárás", hungarian["Close"]);   // the texts of L.Pick go by their English
        var wrong = hungarian
            .Where(p => !Placeholders(p.Key).SetEquals(Placeholders(p.Value)))
            .Select(p => p.Key + "  ->  " + p.Value).ToList();
        Assert.True(wrong.Count == 0, "Segnaposto diversi tra italiano e ungherese:\n" + string.Join("\n", wrong.Take(15)));
    }

    [Fact]
    public void NoInterpolatedStringInsideATranslation()
    {
        // L.T($"...{x}...") can never match a key: the values must go through L.F("... {0} ...", x)
        var bad = LocalizationKeys.SourceFiles(RepoRoot(), "*.cs")
            .SelectMany(f => File.ReadLines(f).Select((line, i) => (f, i, line)))
            .Where(x => Regex.IsMatch(x.line, @"\bL\.[TF]\(\s*\$"))
            .Select(x => $"{Path.GetFileName(x.f)}:{x.i + 1}").ToList();
        Assert.True(bad.Count == 0, "L.T/L.F con una stringa $\"...\": usa L.F con {0}:\n" + string.Join("\n", bad));
    }

    [Fact]
    public void ItalianStaysItalianAndTheDictionaryIsEmbedded()
    {
        // L.Use(English) is never called here: the language is global and the other tests, run in parallel, expect Italian
        Assert.False(L.IsEnglish);
        Assert.Equal("Impostazioni", L.T("Impostazioni"));
        Assert.Equal("Settings", L.EnglishDictionary()["Impostazioni"]);
    }

    [Fact]
    public void NumberedNamesKeepTheirNumber()
    {
        var en = L.EnglishDictionary();
        Assert.Equal("Verse 2", L.Numbered("Strofa 2", en));
        Assert.Equal("Refrain", L.Numbered("Ritornello", en));
        Assert.Equal("Coda 1", L.Numbered("Coda 1", en));
        Assert.Equal("Alleluia 2", L.Numbered("Alleluia 2", en));   // a name of the user's: untouched
        Assert.Equal("Strofa 2", L.Numbered("Strofa 2"));            // Italian: as written
    }

    [Fact]
    public void NumbersFollowTheLanguageNotWindows()
    {
        Assert.Equal("1,5", L.F("{0}", 1.5));   // the tests run in Italian whatever the PC is set to
        Assert.Equal(".", System.Globalization.CultureInfo.GetCultureInfo("en-GB").NumberFormat.NumberDecimalSeparator);
    }

    private static HashSet<string> Placeholders(string text) =>
        Regex.Matches(text.Replace("{{", "").Replace("}}", ""), @"\{(\d+)(?:[,:][^}]*)?\}").Select(m => m.Groups[1].Value).ToHashSet();

    internal static string RepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "Ripieno.sln"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("Ripieno.sln non trovato sopra " + AppContext.BaseDirectory);
    }
}

/// <summary>Finds the Italian texts the program shows: L.T / L.F literals in the code, plain captions in the XAML.</summary>
internal static class LocalizationKeys
{
    private static readonly string[] Projects = ["src/Ripieno.Player", "src/Ripieno.Avalonia/Shared", "src/Ripieno.Player.Engine", "src/Ripieno.Core", "src/Ripieno.Conversion"];

    public static IEnumerable<string> All(string root) =>
        SourceFiles(root, "*.cs").SelectMany(f => FromCode(File.ReadAllText(f)))
            .Concat(SourceFiles(root, "*.xaml").SelectMany(f => FromXaml(File.ReadAllText(f))));

    public static IEnumerable<string> SourceFiles(string root, string pattern) =>
        Projects.Select(p => Path.Combine(root, p)).Where(Directory.Exists)
            .SelectMany(p => Directory.EnumerateFiles(p, pattern, SearchOption.AllDirectories))
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                        && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar));

    private static readonly Regex XamlCaption = new(@"\b(?:Text|Content|ToolTip|Header|Title)=""([^""{][^""]*)""", RegexOptions.Compiled);

    public static IEnumerable<string> FromXaml(string xaml)
    {
        foreach (Match m in XamlCaption.Matches(xaml))
        {
            string text = WebUtility.HtmlDecode(m.Groups[1].Value);
            if (HasWords(text)) yield return text;
        }
    }

    /// <summary>The literal (or literals joined by +) given first to L.T( or L.F(.</summary>
    public static IEnumerable<string> FromCode(string code)
    {
        foreach (Match m in Regex.Matches(code, @"\bL\.[TF]\("))
        {
            int i = m.Index + m.Length;
            var text = new StringBuilder();
            bool any = false;
            while (true)
            {
                i = SkipSpace(code, i);
                if (!TryLiteral(code, ref i, text)) break;
                any = true;
                i = SkipSpace(code, i);
                if (i < code.Length && code[i] == '+') { i++; continue; }
                break;
            }
            if (any && HasWords(text.ToString())) yield return text.ToString();
        }
    }

    private static bool HasWords(string text) => text.Any(char.IsLetter);

    private static int SkipSpace(string code, int i)
    {
        while (i < code.Length)
        {
            if (char.IsWhiteSpace(code[i])) i++;
            else if (code[i] == '/' && i + 1 < code.Length && code[i + 1] == '/') { while (i < code.Length && code[i] != '\n') i++; }
            else break;
        }
        return i;
    }

    private static bool TryLiteral(string code, ref int i, StringBuilder text)
    {
        if (i < code.Length && code[i] == '@' && i + 1 < code.Length && code[i + 1] == '"')
        {
            i += 2;
            while (i < code.Length)
            {
                if (code[i] == '"' && i + 1 < code.Length && code[i + 1] == '"') { text.Append('"'); i += 2; }
                else if (code[i] == '"') { i++; return true; }
                else text.Append(code[i++]);
            }
            return true;
        }
        if (i >= code.Length || code[i] != '"') return false;
        i++;
        while (i < code.Length && code[i] != '"')
        {
            if (code[i] == '\\' && i + 1 < code.Length)
            {
                char e = code[i + 1];
                i += 2;
                switch (e)
                {
                    case 'n': text.Append('\n'); break;
                    case 'r': text.Append('\r'); break;
                    case 't': text.Append('\t'); break;
                    case '0': text.Append('\0'); break;
                    case 'u':
                        text.Append((char)Convert.ToInt32(code.Substring(i, 4), 16));
                        i += 4;
                        break;
                    default: text.Append(e); break;   // \" \\ \'
                }
            }
            else text.Append(code[i++]);
        }
        i++;
        return true;
    }
}
