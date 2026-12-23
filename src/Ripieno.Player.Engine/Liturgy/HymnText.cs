namespace Ripieno.Player.Engine.Liturgy;

/// <summary>
/// The words of a hymn from a plain text file beside the MIDI (same name, .txt): one stanza per block separated by
/// blank lines. A line like "Rit." or "Ritornello" opens the refrain, which is shown after every stanza.
/// </summary>
public static class HymnText
{
    /// <summary>The stanzas in order; the refrain (if any) is appended to each stanza's text.</summary>
    public static IReadOnlyList<string> Stanzas(string text)
    {
        var blocks = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split("\n\n", StringSplitOptions.RemoveEmptyEntries)
            .Select(b => b.Trim()).Where(b => b.Length > 0).ToList();
        string? refrain = null;
        var stanzas = new List<string>();
        foreach (var block in blocks)
        {
            var lines = block.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            if (lines.Count == 0) continue;
            if (IsRefrainMark(lines[0]))
            {
                refrain = string.Join('\n', lines.Skip(1));
                continue;
            }
            stanzas.Add(string.Join('\n', lines));
        }
        if (refrain is { Length: > 0 }) stanzas = stanzas.Select(s => s + "\n\n" + refrain).ToList();
        return stanzas;
    }

    private static bool IsRefrainMark(string line)
    {
        string l = line.TrimEnd('.', ':').Trim();
        return l.Equals("Rit", StringComparison.OrdinalIgnoreCase) || l.Equals("Ritornello", StringComparison.OrdinalIgnoreCase)
            || l.Equals("Refrain", StringComparison.OrdinalIgnoreCase) || l.Equals("Chorus", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The text file that goes with a MIDI, or null when there is none.</summary>
    public static string? FileBeside(string midiPath)
    {
        string txt = Path.ChangeExtension(midiPath, ".txt");
        return File.Exists(txt) ? txt : null;
    }
}
