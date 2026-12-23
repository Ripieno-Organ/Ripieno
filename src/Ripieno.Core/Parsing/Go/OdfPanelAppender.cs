using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Ripieno.Core.Models.Go;

namespace Ripieno.Core.Parsing.Go;

/// <summary>
/// Puts one more [PanelNNN] into an existing .organ by editing its text: every other line of
/// the file stays exactly as it was, so organs written by other tools lose nothing. A panel
/// with the same name is replaced in place (exporting again overwrites the previous export).
/// </summary>
public static partial class OdfPanelAppender
{
    [GeneratedRegex(@"^\s*\[(?<name>[^\]]+)\]\s*$")]
    private static partial Regex SectionHeader();

    [GeneratedRegex(@"^Panel(?<n>\d{3})(Image\d{3}|Element\d{3})?$", RegexOptions.IgnoreCase)]
    private static partial Regex PanelSection();

    /// <summary>Writes the panel into the file and returns its number (1 = first panel after Panel000).</summary>
    public static int Put(string organPath, GoPanel panel)
    {
        var encoding = Encoding.GetEncoding("iso-8859-1");
        string text = Ripieno.Core.Io.OrganFiles.ReadAllText(organPath, encoding);
        string result = Put(text, panel, out int number);
        Ripieno.Core.Io.OrganFiles.WriteAllText(organPath, result, encoding);
        return number;
    }

    public static string Put(string odfText, GoPanel panel, out int number)
    {
        string newline = odfText.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var lines = odfText.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        if (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);

        var sections = Sections(lines);
        int count = NumberOfPanels(lines, sections, out int countLine);
        number = ExistingPanel(lines, sections, panel.Name) ?? count + 1;

        var body = new OdfWriter().FormatPanel(panel, number).Replace("\r\n", "\n", StringComparison.Ordinal)
            .TrimEnd('\n').Split('\n').ToList();

        // Drop the old panel with this number (if any), remembering where it stood
        int insertAt = -1;
        for (int s = sections.Count - 1; s >= 0; s--)
        {
            var m = PanelSection().Match(sections[s].Name);
            if (!m.Success || int.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture) != number) continue;
            lines.RemoveRange(sections[s].Start, sections[s].End - sections[s].Start);
            insertAt = sections[s].Start;
            if (countLine > sections[s].Start) countLine -= sections[s].End - sections[s].Start;
        }
        if (insertAt < 0)
        {
            if (lines.Count > 0 && lines[^1].Trim().Length > 0) lines.Add("");
            insertAt = lines.Count;
        }
        lines.InsertRange(insertAt, body.Append(""));

        if (number > count)
        {
            if (countLine >= 0) lines[countLine] = "NumberOfPanels=" + number.ToString(CultureInfo.InvariantCulture);
            else lines.Insert(OrganSectionBodyStart(lines), "NumberOfPanels=" + number.ToString(CultureInfo.InvariantCulture));
        }
        return string.Join(newline, lines) + newline;
    }

    private sealed record Section(string Name, int Start, int End);

    private static List<Section> Sections(List<string> lines)
    {
        var result = new List<Section>();
        for (int i = 0; i < lines.Count; i++)
        {
            var m = SectionHeader().Match(lines[i]);
            if (!m.Success) continue;
            if (result.Count > 0) result[^1] = result[^1] with { End = i };
            result.Add(new Section(m.Groups["name"].Value.Trim(), i, lines.Count));
        }
        return result;
    }

    private static int NumberOfPanels(List<string> lines, List<Section> sections, out int line)
    {
        line = -1;
        var organ = sections.FirstOrDefault(s => s.Name.Equals("Organ", StringComparison.OrdinalIgnoreCase));
        if (organ == null) throw new InvalidDataException("Il file non ha la sezione [Organ]");
        for (int i = organ.Start + 1; i < organ.End; i++)
        {
            var (key, value) = KeyValue(lines[i]);
            if (!key.Equals("NumberOfPanels", StringComparison.OrdinalIgnoreCase)) continue;
            line = i;
            return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : 0;
        }
        return 0;
    }

    private static int? ExistingPanel(List<string> lines, List<Section> sections, string name)
    {
        foreach (var s in sections)
        {
            var m = PanelSection().Match(s.Name);
            if (!m.Success || m.Groups[1].Success) continue;
            int n = int.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture);
            if (n == 0) continue;
            for (int i = s.Start + 1; i < s.End; i++)
            {
                var (key, value) = KeyValue(lines[i]);
                if (key.Equals("Name", StringComparison.OrdinalIgnoreCase) && value == name) return n;
            }
        }
        return null;
    }

    private static int OrganSectionBodyStart(List<string> lines)
    {
        for (int i = 0; i < lines.Count; i++)
        {
            var m = SectionHeader().Match(lines[i]);
            if (m.Success && m.Groups["name"].Value.Trim().Equals("Organ", StringComparison.OrdinalIgnoreCase)) return i + 1;
        }
        return lines.Count;
    }

    private static (string Key, string Value) KeyValue(string line)
    {
        int eq = line.IndexOf('=', StringComparison.Ordinal);
        return eq < 0 || line.TrimStart().StartsWith(';') ? ("", "") : (line[..eq].Trim(), line[(eq + 1)..].Trim());
    }
}
