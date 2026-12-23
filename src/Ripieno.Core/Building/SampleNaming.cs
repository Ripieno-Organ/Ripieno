using System.Globalization;
using System.Text.RegularExpressions;

namespace Ripieno.Core.Building;

/// <summary>
/// Reads what the names of a sample folder say: the MIDI note of a WAV file, whether it is a
/// release, the footage and the clean name of a rank folder.
///
/// Note numbering follows GrandOrgue and Jeux d'orgues sample sets: the number in a file name is
/// the MIDI note of the KEY the pipe is drawn on (036 = C2 = MIDI 36, middle C = C4 = 60), whatever
/// the footage of the rank. Note names use the same octave convention (scientific pitch: C4 = 60,
/// C-1 = 0) and accept English (C#, Db, Bb, B), German (Cis, Des, Fis, Es, As, H) and Italian
/// (Do, Re#, Sib, Sol) spellings. "B" is the English B (MIDI 11 in the octave), as in GrandOrgue's
/// key names; the German B-flat must be written Bb, Ais or Sib.
/// </summary>
public static class SampleNaming
{
    /// <summary>Names of a subfolder holding release samples (compared ignoring case).</summary>
    public static readonly IReadOnlyCollection<string> ReleaseFolderNames =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "rel", "release", "releases", "rilascio", "rilasci" };

    public static bool IsReleaseFolderName(string folderName) => ReleaseFolderNames.Contains(folderName.Trim());

    // "rel036", "rel_036", "release-036" / "036-rel", "036_release", "036 rel" / "036-r", "036_r"
    private static readonly Regex ReleasePrefix = new(@"^(?:release|rel)(?=[\s_\-.\d]|$)[\s_\-.]*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex ReleaseSuffix = new(@"[\s_\-.]+(?:release|rel|r)$|(?<=\d)(?:rel|r)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// Whether the file name (without extension) marks a release sample, and the name with the
    /// marker removed so the note can be read from what is left.
    /// </summary>
    public static bool TryStripReleaseMarker(string stem, out string withoutMarker)
    {
        var m = ReleasePrefix.Match(stem);
        if (m.Success && m.Length < stem.Length)
        {
            withoutMarker = stem.Substring(m.Length);
            return true;
        }
        m = ReleaseSuffix.Match(stem);
        if (m.Success && m.Index > 0)
        {
            withoutMarker = stem.Substring(0, m.Index);
            return true;
        }
        withoutMarker = stem;
        return false;
    }

    private static readonly Regex LeadingNumber = new(@"^\s*(\d{1,3})(?!\d)", RegexOptions.CultureInvariant);
    private static readonly Regex PrefixedNumber = new(@"(?:pipe|note|nota|key|tasto|canna)[\s_\-.]*(\d{1,3})(?!\d)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex NoteName = new(
        @"(?<![A-Za-z])(?<name>do|re|mi|fa|sol|la|si|[a-h])(?<acc>is|es|s|#|b|♯|♭)?(?<oct>-1|[0-9])(?!\d)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex AnyNumber = new(@"(?<!\d)(\d{2,3})(?!\d)", RegexOptions.CultureInvariant);

    /// <summary>
    /// The MIDI note a file name states, or null. In order of trust: a leading number ("036-c",
    /// "36 C"), a number after pipe/note/key ("pipe036"), a note name with octave ("C2", "c#3",
    /// "Fis3"), the last 2-3 digit number anywhere in the name.
    /// </summary>
    public static int? ParseMidiNote(string stem)
    {
        var m = LeadingNumber.Match(stem);
        if (m.Success && TryMidi(m.Groups[1].Value, out int n)) return n;

        m = PrefixedNumber.Match(stem);
        if (m.Success && TryMidi(m.Groups[1].Value, out n)) return n;

        foreach (Match nm in NoteName.Matches(stem))
        {
            int? fromName = NoteFromName(nm.Groups["name"].Value, nm.Groups["acc"].Value, nm.Groups["oct"].Value);
            if (fromName != null) return fromName;
        }

        var all = AnyNumber.Matches(stem);
        if (all.Count > 0 && TryMidi(all[^1].Groups[1].Value, out n)) return n;
        return null;
    }

    private static bool TryMidi(string digits, out int note) =>
        int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out note) && note is >= 0 and <= 127;

    private static int? NoteFromName(string name, string accidental, string octaveText)
    {
        int? pc = name.ToLowerInvariant() switch
        {
            "c" or "do" => 0,
            "d" or "re" => 2,
            "e" or "mi" => 4,
            "f" or "fa" => 5,
            "g" or "sol" => 7,
            "a" or "la" => 9,
            "b" or "h" or "si" => 11,
            _ => null,
        };
        if (pc == null) return null;
        string acc = accidental.ToLowerInvariant();
        int shift = acc switch
        {
            "#" or "is" or "♯" => 1,
            "b" or "es" or "♭" => -1,
            "s" => name.Length == 1 && "ae".Contains(name.ToLowerInvariant()[0]) ? -1 : int.MinValue, // As, Es
            _ => 0,
        };
        if (shift == int.MinValue) return null;
        if (!int.TryParse(octaveText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int octave)) return null;
        int midi = 12 * (octave + 1) + pc.Value + shift;
        return midi is >= 0 and <= 127 ? midi : null;
    }

    // ------------------------------------------------------------------ footage

    // 8', 16 ', 2 2/3', 1-3/5', 16ft, 8 ft, 8’ (typographic quotes too). A folder name cannot hold
    // a slash on Windows, so the fraction may also be written 2 2-3, 2-2-3, 1_3_5 or 2 2:3.
    private static readonly Regex FootageWithUnit = new(
        @"(?<![\d/])(?<whole>\d{1,2})(?:[\s\-_]+(?<num>\d)[/\-_:](?<den>\d))?\s*(?:'|’|′|ft\b|feet\b|piedi\b)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    // 2 2/3, 1 3/5, 1-1/3, 2 2-3 without a unit
    private static readonly Regex FootageFraction = new(
        @"(?<![\d/])(?<whole>\d{1,2})[\s\-_]+(?<num>\d)[/\-_:](?<den>\d)(?![\d/])", RegexOptions.CultureInvariant);
    // a lone 32, 16, 8, 4, 2 or 1 as a word of its own ("Principale 8")
    private static readonly Regex FootagePlain = new(
        @"(?<![A-Za-z0-9/.,])(?<whole>32|16|8|4|2|1)(?![A-Za-z0-9/.,'])", RegexOptions.CultureInvariant);

    /// <summary>
    /// The footage a folder name states ("Principale 8'", "Nasardo 2 2/3", "Bourdon 16ft",
    /// "Flauto 4"), as feet and as display text ("2 2/3'"), plus the name without it. False when
    /// the name holds no footage.
    /// </summary>
    public static bool TryParseFootage(string folderName, out double feet, out string text, out string nameWithoutFootage)
    {
        foreach (var regex in new[] { FootageWithUnit, FootageFraction, FootagePlain })
        {
            var m = regex.Match(folderName);
            if (!m.Success) continue;
            int whole = int.Parse(m.Groups["whole"].Value, CultureInfo.InvariantCulture);
            double value = whole;
            text = whole.ToString(CultureInfo.InvariantCulture);
            if (m.Groups["num"].Success)
            {
                int num = int.Parse(m.Groups["num"].Value, CultureInfo.InvariantCulture);
                int den = int.Parse(m.Groups["den"].Value, CultureInfo.InvariantCulture);
                if (den == 0 || num >= den) continue;
                value += num / (double)den;
                text += $" {num}/{den}";
            }
            if (value <= 0 || value > 64) continue;
            feet = value;
            text += "'";
            nameWithoutFootage = folderName.Remove(m.Index, m.Length);
            return true;
        }
        feet = 0;
        text = string.Empty;
        nameWithoutFootage = folderName;
        return false;
    }

    /// <summary>GrandOrgue HarmonicNumber = 64 / footage (8' = 8, 4' = 16, 16' = 4, 2 2/3' = 24).</summary>
    public static int HarmonicNumberFromFootage(double feet) =>
        feet > 0 ? Math.Clamp((int)Math.Round(64 / feet), 1, 1024) : 8;

    /// <summary>
    /// Semitones between the key and the pitch the pipe sounds: 0 for 8', 12 for 4', 19 for 2 2/3'.
    /// Exact (not rounded): a Tierce sounds 27.86 equal semitones above its key.
    /// </summary>
    public static double SoundingOffsetSemitones(double feet) => feet > 0 ? 12 * Math.Log2(8 / feet) : 0;

    private static readonly string[] PitchClassNames = { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };

    /// <summary>Note name for messages, same octave convention as the parser (36 = "C2").</summary>
    public static string FormatNote(int midi) => $"{PitchClassNames[((midi % 12) + 12) % 12]}{midi / 12 - 1}";

    /// <summary>Key used to pair a release with the attack of the same file name ("036-C" = "036 c").</summary>
    public static string StemKey(string stem) =>
        Regex.Replace(stem.ToLowerInvariant(), @"[\s_\-.]+", " ").Trim();

    /// <summary>Folder name made readable: underscores and dashes become spaces, no doubled spaces.</summary>
    public static string CleanName(string raw)
    {
        string s = Regex.Replace(raw, @"[_\-]+", " ");
        s = Regex.Replace(s, @"\s+", " ").Trim(' ', '.', ',', '(', ')', '[', ']');
        s = Regex.Replace(s, @"\(\s*\)|\[\s*\]", "").Trim();
        return s;
    }
}
