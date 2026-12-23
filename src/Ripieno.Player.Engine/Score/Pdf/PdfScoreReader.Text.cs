using System.Globalization;
using System.Text.RegularExpressions;

namespace Ripieno.Player.Engine.Score.Pdf;

public static partial class PdfScoreReader
{
    private sealed record Token(string Text, double X, double Right, double Y, double Size);

    /// <summary>Letters on one baseline, cut into words where there is a space or a gap.</summary>
    private static List<List<Token>> TextRows(PageContent c)
    {
        var rows = new List<List<Text>>();
        foreach (var t in c.Texts.OrderBy(t => t.Y).ThenBy(t => t.X))
        {
            var row = rows.FirstOrDefault(r => Math.Abs(r[0].Y - t.Y) < 0.8 && Math.Abs(r[0].Size - t.Size) < 1.5);
            if (row == null) rows.Add([t]); else row.Add(t);
        }
        var result = new List<List<Token>>();
        foreach (var row in rows)
        {
            var tokens = new List<Token>();
            var current = new List<Text>();
            void Flush()
            {
                if (current.Count > 0) tokens.Add(new Token(Letters(string.Concat(current.Select(l => l.Value))), current[0].X, current.Max(l => l.Right), current[0].Y, current[0].Size));
                current.Clear();
            }
            foreach (var l in row.OrderBy(l => l.X))
            {
                if (string.IsNullOrWhiteSpace(l.Value) || l.Value == " ") { Flush(); continue; }
                // Letters of a word follow each other exactly (each starts where the one before ends); MuseScore places every
                // syllable on its own, so even a tight «la tua» leaves a gap of most of a point
                if (current.Count > 0 && l.X - (current[^1].X + current[^1].W) > l.Size * 0.05) Flush();
                current.Add(l);
            }
            Flush();
            if (tokens.Count > 0) result.Add(tokens);
        }
        return result;
    }

    /// <summary>
    /// A typeface joins «fi», «fl», «ff» into one sign (U+FB00..FB06) and the PDF keeps it as one character: in the words
    /// of a canto they are the letters themselves («affidare», not «afﬁdare»: searched, shown and edited as letters).
    /// </summary>
    internal static string Letters(string text)
    {
        if (!text.Any(ch => ch is >= 'ﬀ' and <= 'ﬆ')) return text;
        return string.Concat(text.Select(ch => ch is >= 'ﬀ' and <= 'ﬆ' ? ch.ToString().Normalize(System.Text.NormalizationForm.FormKC) : ch.ToString()));
    }

    /// <summary>Title (the biggest words at the top), composer (on the right under it) and tempo («♩ = 110»).</summary>
    private static void ReadHeading(PageContent c, PdfScore score)
    {
        var staves = FindStaves(c);
        double firstStaff = staves.Count > 0 ? staves.Min(s => s.Top) : c.Height;
        var rows = TextRows(c).Where(r => r[0].Y < firstStaff - 2).ToList();
        if (rows.Count > 0)
        {
            var title = rows.MaxBy(r => r[0].Size)!;
            score.Title = string.Join(" ", title.Select(t => t.Text));
            var composer = rows.Where(r => !ReferenceEquals(r, title) && r[^1].Right > c.Width * 0.7 && r[0].X > c.Width * 0.5).OrderBy(r => r[0].Y).LastOrDefault();
            if (composer != null) score.Composer = string.Join(" ", composer.Select(t => t.Text));
        }
        foreach (var row in TextRows(c))
        {
            string line = string.Join(" ", row.Select(t => t.Text));
            var m = Regex.Match(line, @"=\s*(\d{2,3})");
            if (m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int bpm) && bpm is >= 30 and <= 240)
            {
                score.Tempo = bpm;
                break;
            }
        }
    }

    /// <summary>
    /// The words under the staves: a row of syllables under a staff, most of them standing under its notes, is a verse
    /// («1.», «2.» in front say which). A hyphen drawn between two syllables makes them one word.
    /// </summary>
    private static void ReadLyrics(PageContent c, List<StaffGeom> staves, List<PdfSystem> systems, Dictionary<(int, int), bool> carry)
    {
        var hyphens = c.Lines.Where(l => l.Horizontal && l.Length > 1 && l.Length < 9).ToList();
        foreach (var row in TextRows(c))
        {
            double y = row[0].Y;
            var above = staves.Where(s => s.Bottom < y && y - s.Bottom < 14 * s.Space).MaxBy(s => s.Bottom);
            if (above?.System is not { } sys || staves.Any(s => s.Top < y && s.Bottom > y)) continue;
            if (row.Max(t => t.Right) < sys.X0) { continue; }   // a staff's name, not words
            var tokens = row.Where(t => t.X > sys.X0 - 40).ToList();
            var verse = new LyricRow { Staff = above, Y = y };
            if (tokens.Count > 0 && Regex.IsMatch(tokens[0].Text, @"^\d+\.$"))
            {
                verse.Verse = int.Parse(tokens[0].Text[..^1], CultureInfo.InvariantCulture);
                verse.Numbered = true;
                tokens.RemoveAt(0);
            }
            // «℟.» before the refrain is not sung
            tokens = tokens.Where(t => !Regex.IsMatch(t.Text, @"^(℟|R/)\.?$")).ToList();
            for (int i = 0; i < tokens.Count; i++)
            {
                var t = tokens[i];
                if (t.Text is "-" or "–") { if (verse.Syllables.Count > 0) verse.Syllables[^1] = verse.Syllables[^1] with { HyphenAfter = true }; continue; }
                string text = t.Text.Replace(" ", " ");
                bool hyphenText = text.EndsWith('-') && text.Length > 1;
                if (hyphenText) text = text[..^1];
                double nextX = i + 1 < tokens.Count ? tokens[i + 1].X : t.Right + 4 * above.Space;
                // A hyphen stands at mid-letter height; the line of a held syllable («vostro___») lies on the baseline
                bool drawn = hyphens.Any(h => h.Left >= t.Right - 0.5 && h.Right <= nextX + 0.5 && h.Y1 < y - t.Size * 0.15 && h.Y1 > y - t.Size * 0.8);
                verse.Syllables.Add((text, t.X, t.Right, hyphenText || drawn));
            }
            if (verse.Syllables.Count == 0) continue;
            // Words under the notes, not a footnote or a heading: most syllables stand under a note of the staff
            var notes = sys.Events.Where(e => !e.Rest && ReferenceEquals(e.Staff, above)).ToList();
            double W = above.Space * 1.3;
            int aligned = verse.Syllables.Count(s => notes.Any(n => Math.Min(Math.Abs((s.X + s.Right) / 2 - (n.X + W / 2)), Math.Abs(s.X - n.X)) < 2 * W));
            if (aligned < 2 || aligned < verse.Syllables.Count * 0.6) continue;
            sys.Lyrics.Add(verse);
        }

        foreach (var sys in systems)
            foreach (var group in sys.Lyrics.GroupBy(r => r.Staff))
            {
                int index = 0;
                foreach (var row in group.OrderBy(r => r.Y))
                {
                    index++;
                    if (!row.Numbered) row.Verse = index;
                    var key = (sys.Staves.IndexOf(row.Staff), row.Verse);
                    bool open = carry.GetValueOrDefault(key);
                    var notes = sys.Events.Where(e => !e.Rest && ReferenceEquals(e.Staff, row.Staff)).OrderBy(e => e.X).ToList();
                    double W = row.Staff.Space * 1.3;
                    foreach (var (text, x, right, hyphenAfter) in row.Syllables)
                    {
                        string syllabic = open ? (hyphenAfter ? "middle" : "end") : (hyphenAfter ? "begin" : "single");
                        open = hyphenAfter;
                        double cx = (x + right) / 2;
                        var target = notes.Where(n => !n.Lyrics.ContainsKey(row.Verse))
                            .Select(n => (Note: n, D: Math.Min(Math.Abs(cx - (n.X + W / 2)), Math.Abs(x - n.X))))
                            .Where(p => p.D < 2.5 * W).OrderBy(p => p.D).Select(p => p.Note).FirstOrDefault();
                        if (target != null) target.Lyrics[row.Verse] = (syllabic, text);
                    }
                    carry[key] = open;
                }
            }
    }

    /// <summary>Names written left of the first system's staves («Solo», «Organo»), for the parts.</summary>
    private static void ReadLabels(PageContent c, List<PdfSystem> systems)
    {
        foreach (var row in TextRows(c))
            foreach (var sys in systems)
            {
                if (row[^1].Right > sys.X0 - 1) continue;
                double y = row[0].Y - row[0].Size * 0.35;
                var st = sys.Staves.Where(s => y > s.Top - 2 * s.Space && y < s.Bottom + 6 * s.Space).OrderBy(s => Math.Abs(y - s.Mid)).FirstOrDefault();
                if (st != null && st.Label.Length == 0) st.Label = string.Join(" ", row.Select(t => t.Text));
            }
    }
}
