using System.IO.Compression;
using System.Text;

namespace Ripieno.Core.Packaging;

/// <summary>
/// An ODF kept as the original text, so packaging can rewrite only the file references and leave
/// everything else (comments, unknown keys, key order, line endings, whitespace) byte for byte.
/// <para>Lines are parsed exactly like GOConfigFileReader::Read: gzip is detected by its
/// signature, a UTF-8 BOM selects UTF-8 (ISO-8859-1 otherwise), lines end at '\n' with an
/// optional '\r', everything from the first ';' is a comment, "[name]" starts a section,
/// "key=value" splits at the first '=' and the key is matched exactly (case-sensitive, not
/// trimmed). File values are trimmed as ReadStringTrim does.</para>
/// </summary>
internal sealed class OdfText
{
    private const string OrganSection = "Organ";

    /// <summary>One file reference: the trimmed value spans [Start, End) of line <see cref="Line"/>.</summary>
    private sealed record FileValue(int Line, int Start, int End, string Value);

    private readonly List<string> _lines = []; // each with its own terminator ("\n", "\r\n" or none)
    private readonly List<FileValue> _files = [];
    private readonly Dictionary<string, string> _organ = new(StringComparer.Ordinal);
    private int _infoFilenameLine = -1;
    private readonly bool _utf8Bom;

    private OdfText(string text, bool utf8Bom)
    {
        _utf8Bom = utf8Bom;
        int pos = 0;
        while (pos < text.Length)
        {
            int nl = text.IndexOf('\n', pos);
            int next = nl < 0 ? text.Length : nl + 1;
            _lines.Add(text[pos..next]);
            pos = next;
        }

        string? section = null;
        for (int i = 0; i < _lines.Count; i++)
        {
            string line = _lines[i];
            int len = line.Length;
            if (len > 0 && line[len - 1] == '\n') len--;
            if (len > 0 && line[len - 1] == '\r') len--;
            int semicolon = line.IndexOf(';', 0, len);
            if (semicolon >= 0)
            {
                len = semicolon;
                while (len > 0 && char.IsWhiteSpace(line[len - 1])) len--;
            }
            if (len == 0) continue;

            if (len > 1 && line[0] == '[')
            {
                int end = len;
                while (end > 0 && char.IsWhiteSpace(line[end - 1])) end--;
                if (end > 1 && line[end - 1] == ']') section = line[1..(end - 1)];
                continue;
            }
            if (section == null) continue;
            int eq = line.IndexOf('=', 0, len);
            if (eq <= 0) continue;

            string key = line[..eq];
            int vs = eq + 1, ve = len;
            if (section == OrganSection)
            {
                _organ[key] = line[vs..ve];
                if (key == "InfoFilename") _infoFilenameLine = i;
            }
            if (!OdfFileReferences.IsOdfFileKey(key)) continue;
            while (vs < ve && char.IsWhiteSpace(line[vs])) vs++;
            while (ve > vs && char.IsWhiteSpace(line[ve - 1])) ve--;
            string value = line[vs..ve];
            if (OdfFileReferences.IsFileReference(value)) _files.Add(new FileValue(i, vs, ve, value));
        }
    }

    public static OdfText Load(string path) => Parse(File.ReadAllBytes(path));

    public static OdfText Parse(byte[] data)
    {
        if (data.Length >= 2 && data[0] == 0x1F && data[1] == 0x8B) // GOCompress: gzip signature
        {
            using var gz = new GZipStream(new MemoryStream(data), CompressionMode.Decompress);
            using var ms = new MemoryStream();
            gz.CopyTo(ms);
            data = ms.ToArray();
        }
        bool bom = data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF;
        string text = bom ? new UTF8Encoding(false).GetString(data, 3, data.Length - 3) : Encoding.Latin1.GetString(data);
        return new OdfText(text, bom);
    }

    /// <summary>The distinct file references, in file order, as written in the ODF (trimmed).</summary>
    public List<string> FileReferences() =>
        _files.Select(f => f.Value).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>A value of the [Organ] section as GO reads it (last occurrence wins), or "".</summary>
    public string OrganValue(string key) => _organ.TryGetValue(key, out var v) ? v : string.Empty;

    /// <summary>
    /// The original bytes (plain, same encoding) with every file reference replaced by
    /// <paramref name="map"/>(value) and, if asked, the [Organ] InfoFilename line removed.
    /// </summary>
    public byte[] Rewrite(Func<string, string> map, bool dropInfoFilename)
    {
        var lines = new List<string>(_lines);
        foreach (var group in _files.GroupBy(f => f.Line))
        {
            string line = lines[group.Key];
            var sb = new StringBuilder();
            int pos = 0;
            foreach (var f in group.OrderBy(f => f.Start))
            {
                sb.Append(line, pos, f.Start - pos).Append(map(f.Value));
                pos = f.End;
            }
            sb.Append(line, pos, line.Length - pos);
            lines[group.Key] = sb.ToString();
        }
        if (dropInfoFilename && _infoFilenameLine >= 0) lines[_infoFilenameLine] = string.Empty;

        string text = string.Concat(lines);
        if (_utf8Bom) return [0xEF, 0xBB, 0xBF, .. new UTF8Encoding(false).GetBytes(text)];
        int bad = text.AsSpan().IndexOfAnyExceptInRange('\u0000', 'ÿ');
        if (bad >= 0)
            throw new OrguePackageException(
                $"Il percorso '{LineAt(text, bad)}' contiene caratteri che un .organ ISO-8859-1 non può scrivere.", []);
        return Encoding.Latin1.GetBytes(text);
    }

    private static string LineAt(string text, int index)
    {
        int s = text.LastIndexOf('\n', index) + 1, e = text.IndexOf('\n', index);
        return text[s..(e < 0 ? text.Length : e)].TrimEnd('\r');
    }
}
