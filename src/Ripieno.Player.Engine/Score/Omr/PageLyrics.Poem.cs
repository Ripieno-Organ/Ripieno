using System.Text;

namespace Ripieno.Player.Engine.Score.Omr;

/// <summary>
/// The stanzas of a psalm printed as a poem under its tone (19 Nov 2026): «2. A noi sottomette i popoli / e le genti…»,
/// numbered, often in two columns, with a small stroke under the vowel of every accent. The tone has a note for the
/// words before the first accent of a line and one for every accent: each line is cut there and laid on the notes.
/// </summary>
public static partial class PageLyrics
{
    /// <summary>A line of such a stanza: its words, and where in them the accents fall (the place of each underlined vowel).</summary>
    internal sealed record PoemLine(string Text, IReadOnlyList<int> Accents);

    private const string Vowels = "aeiouyàáâäèéêëìíîïòóôöùúûüæœ";

    private static bool IsVowel(char c) => Vowels.Contains(char.ToLowerInvariant(c));

    /// <summary>
    /// Where the syllable of the vowel at <paramref name="at"/> begins: the consonants before it are sung with it, and so
    /// is an «i» or «u» gliding into it («gio», «pie»); of two consonants alike, or after l m n r, the first closes the
    /// syllable before («bat-te», «al-tis»).
    /// </summary>
    internal static int Onset(string text, int at)
    {
        int from = at;
        if (from > 1 && char.ToLowerInvariant(text[from - 1]) is 'i' or 'u' && char.IsLetter(text[from - 2]) && !IsVowel(text[from - 2])) from--;
        int vowel = from;
        while (from > 0 && char.IsLetter(text[from - 1]) && !IsVowel(text[from - 1])) from--;
        bool inside = from > 0 && char.IsLetter(text[from - 1]);
        if (inside && vowel - from >= 2 && (char.ToLowerInvariant(text[from]) == char.ToLowerInvariant(text[from + 1]) || char.ToLowerInvariant(text[from]) is 'l' or 'm' or 'n' or 'r'))
            from++;
        return from;
    }

    /// <summary>
    /// What is said on each of <paramref name="notes"/> notes: the words before the first accent, then from every accent
    /// to the next. A line that begins on its accent leaves the first note bare. Null when the accents seen are not as
    /// many as the notes need.
    /// </summary>
    internal static List<(string Text, bool Continues)>? Pieces(PoemLine line, int notes)
    {
        string text = line.Text;
        var cuts = line.Accents.Where(a => a >= 0 && a < text.Length).Select(a => Onset(text, a)).Distinct().Order().ToList();
        if (cuts.Count == 0) return null;
        var pieces = new List<(string Text, bool Continues)>();
        void Add(int from, int to)
        {
            string piece = string.Join(Elision, text[from..to].Split(' ', StringSplitOptions.RemoveEmptyEntries));
            pieces.Add((piece.Length == 0 ? StanzaWords.Blank : piece, to < text.Length && char.IsLetter(text[to - 1]) && char.IsLetter(text[to])));
        }
        if (cuts[0] > 0 && text[..cuts[0]].Trim().Length > 0) Add(0, cuts[0]);
        else if (cuts.Count == notes - 1) pieces.Add((StanzaWords.Blank, false));
        for (int i = 0; i < cuts.Count; i++) Add(cuts[i], i + 1 < cuts.Count ? cuts[i + 1] : text.Length);
        return pieces.Count == notes ? pieces : null;
    }

    private sealed class PoemStanza
    {
        public int Number;
        public List<PoemLine> Lines = [];
    }

    private static void ReadPoem(List<Block> blocks, Dictionary<int, PageInk?> inks, PaddleOcr ocr,
        Dictionary<(int Part, int Staff), List<StanzaWords.PageSyllable>> syllables, HashSet<int> used, List<string> doubts, CancellationToken cancel)
    {
        var first = blocks.FirstOrDefault(b => b.System.Recited && b.Rows.Count > 0);
        if (first == null) { ReadHymnPoem(blocks, inks, ocr, syllables, used, doubts, cancel); return; }
        var tone = blocks.Where(b => b.System.Recited && b.Rows.Count > 0 && b.Part == first.Part && b.StaffInPart == first.StaffInPart).ToList();
        // A bar of the tone for the words before the first accent of a line and one for every accent: what is said in a
        // bar goes on its first note
        var notes = tone.SelectMany(b => b.Notes.Select(n => n.Place)).GroupBy(n => n.Measure).Select(g => g.MinBy(n => n.Column)!).ToList();
        var last = tone[^1];
        if (notes.Count == 0 || inks.GetValueOrDefault(last.Sheet.Number) is not { } ink) return;


        // Everything printed under the last system of the tone, down to the next system or the end of the page. Stanzas
        // stand in columns that are not level with one another: every block of text (pieces of ink close to each other)
        // is read by itself, row by row
        var stanzas = FindStanzas(last, ink, ocr, cancel);

        if (!syllables.TryGetValue((first.Part, first.StaffInPart), out var onStaff)) syllables[(first.Part, first.StaffInPart)] = onStaff = [];
        foreach (var stanza in stanzas.Where(s => !used.Contains(s.Number)).GroupBy(s => s.Number).Select(g => g.First()))
        {
            int lines = stanza.Lines.Count;
            bool whole = true;
            // The bars of a line: the tone shared out evenly among the lines of the stanza. When one bar is wanting for
            // that, it is the first of the tone (read as part of the header): the first line begins on its first accent
            int per = (notes.Count + lines - 1) / lines, wanting = per * lines - notes.Count;
            for (int i = 0; i < lines; i++)
            {
                int from = wanting == 1 ? Math.Max(0, i * per - 1) : i * notes.Count / lines;
                int to = wanting == 1 ? (i + 1) * per - 1 : (i + 1) * notes.Count / lines;
                if (to <= from) continue;
                var pieces = Pieces(stanza.Lines[i], wanting == 1 ? per : to - from);
                if (pieces != null && wanting == 1 && i == 0)
                {
                    var (lead, goesOn) = pieces[0];
                    pieces.RemoveAt(0);
                    if (lead != StanzaWords.Blank) pieces[0] = (lead + (goesOn ? "" : Elision.ToString()) + pieces[0].Text, pieces[0].Continues);
                }
                if (pieces == null)
                {
                    // Not every accent was seen: the line is said on the first note of its part of the tone
                    whole = false;
                    pieces = [(string.Join(Elision, stanza.Lines[i].Text.Split(' ', StringSplitOptions.RemoveEmptyEntries)), false)];
                }
                for (int k = 0; k < pieces.Count; k++)
                    if (pieces[k].Text != StanzaWords.Blank)
                        onStaff.Add(new StanzaWords.PageSyllable(notes[from + k].Measure, notes[from + k].Column, stanza.Number, pieces[k].Text, pieces[k].Continues));
                Trace?.Invoke($"  strofa {stanza.Number} riga {i + 1}: {string.Join(" | ", pieces.Select(p => p.Text + (p.Continues ? "-" : "")))}");
            }
            if (!whole) doubts.Add(L.F("strofa {0}: non vedo tutti gli accenti, una riga è messa intera sulla sua prima nota", stanza.Number));
        }
    }

    /// <summary>
    /// The numbered stanzas printed under the last system <paramref name="last"/> («2. …», in one or more columns), read
    /// row by row; a row before any number (a title, a footer) is left out.
    /// </summary>
    private static List<PoemStanza> FindStanzas(Block last, PageInk ink, PaddleOcr ocr, CancellationToken cancel)
    {
        var staff = last.System.Staves[^1];
        int inter = last.Sheet.Interline, margin = Math.Max(2, inter / 4);
        int at = last.Sheet.Systems.ToList().IndexOf(last.System);
        var next = at + 1 < last.Sheet.Systems.Count ? last.Sheet.Systems[at + 1].Staves.FirstOrDefault() : null;
        // (under the rows sung on that staff itself, which are read already)
        float sung = last.System.Staves.Count == last.Staff + 1 ? last.Rows.Max(r => r.Baseline) + inter : 0;
        var strip = ink.Strip(staff.Left - 2 * inter, staff.Right + inter, x => (int)(staff.BottomAt(x) + sung) + margin,
            x => next == null ? ink.Height - 1 : (int)next.TopAt(x) - margin);
        var letters = strip.Blobs.Where(b => !b.Cut && b.Height >= inter * 0.35f && b.Height <= inter * 2.2f && b.Width <= inter * 3).ToList();
        var group = Enumerable.Range(0, letters.Count).ToArray();
        int Root(int i) { while (group[i] != i) i = group[i] = group[group[i]]; return i; }
        for (int i = 0; i < letters.Count; i++)
            for (int j = i + 1; j < letters.Count; j++)
                if (letters[j].Left - letters[i].Right <= 2.5f * inter && letters[i].Left - letters[j].Right <= 2.5f * inter
                    && letters[j].Top - letters[i].Bottom <= 1.8f * inter && letters[i].Top - letters[j].Bottom <= 1.8f * inter)
                    group[Root(i)] = Root(j);

        var stanzas = new List<PoemStanza>();
        int count = 0;
        foreach (var block in Enumerable.Range(0, letters.Count).GroupBy(Root).Select(g => g.Select(i => letters[i]).ToList())
            .OrderBy(g => g.Min(b => b.Top)).ThenBy(g => g.Min(b => b.Left)))
        {
            int left = block.Min(b => b.Left), right = block.Max(b => b.Right), top = block.Min(b => b.Top), bottom = block.Max(b => b.Bottom);
            if (block.Count < 8 || right - left < 6 * inter) continue;
            // A staff of its own for the block: as wide, lying right over its first row and bent like the real one
            float lift = top - inter - margin - staff.BottomAt((left + right) / 2f);   // (room for the accent of a capital)
            var line = staff.BottomLine.Select(p => (p.X, p.Y + lift)).ToArray();
            var over = staff with { Left = left + 2 * inter - 6, Right = Math.Max(left + 2 * inter, right - inter + 6), TopLine = line, BottomLine = line };
            PoemStanza? stanza = null;
            foreach (var row in LyricRows.Find(ink, over, inter, last.Sheet.StemWidth, x => bottom + margin).OrderBy(r => r.Baseline))
            {
                cancel.ThrowIfCancellationRequested();
                // Two words printed close are one chunk on a row of the tone; here every blank as wide as a third of a
                // letter and more parts two words
                for (int i = 0; i < row.Chunks.Count; i++)
                    if (LyricRows.Blanks(row.Chunks[i]).Where(b => b.Gap >= 0.4f * row.XHeight).Select(b => LyricRows.Cut(row.Chunks[i], b.At))
                        .FirstOrDefault(h => h.Left.Letters > 0 && h.Right.Letters > 0) is { Left: not null } halves)
                    {
                        row.Chunks.RemoveAt(i);
                        row.Chunks.InsertRange(i--, [halves.Left, halves.Right]);
                    }
                if (row.Chunks.Count == 0) continue;
                var (texts, _, numbers) = ReadRow(row, ocr, $"p{last.Sheet.Number}-poesia-r{++count}", null);
                int number = numbers.Count > 0 && numbers[0].Value <= 99 ? numbers[0].Value : 0;
                var chunks = Enumerable.Range(0, row.Chunks.Count).Where(i => texts[i].Length > 0).ToList();
                if (number > 0) stanzas.Add(stanza = new PoemStanza { Number = number });
                if (stanza == null || chunks.Count == 0) continue;   // a title, a footer: under no number
                var words = LineOf(ink, row, texts, chunks);
                stanza.Lines.Add(words);
                Trace?.Invoke($"  poesia, strofa {stanza.Number}: {words.Text}  [accenti: {string.Join(" ", words.Accents.Select(a => words.Text[a]))}]");
            }
        }
        return stanzas;
    }

    /// <summary>
    /// The short strokes printed under single letters of a row, between two columns: a flat run of ink just under the
    /// baseline, half a letter wide or more, that stands free at both its ends (the letter over it may touch it in the
    /// middle). The tail of a g closes a loop: its ends go up into the letter; a p comes straight down; a comma is narrow.
    /// </summary>
    private static List<(int Left, int Right)> Strokes(PageInk ink, LyricRow row, int left, int right)
    {
        float xh = row.XHeight;
        int from = Math.Max(2, (int)MathF.Round(0.08f * xh)), to = (int)MathF.Round(0.5f * xh), thick = Math.Max(3, (int)(0.3f * xh));
        var found = new List<(int Left, int Right)>();
        // Free: going up from the run the ink ends soon, with a blank over it, before the letters begin
        bool Free(int x, int y, int baseline)
        {
            int topY = y, bottomY = y;
            while (ink[x, topY - 1]) topY--;
            while (ink[x, bottomY + 1]) bottomY++;
            if (topY <= baseline || bottomY - topY + 1 > thick) return false;
            for (int up = topY - 1; up > baseline; up--) if (ink[x, up]) return false;   // (the loop of a g closes over its tail)
            return true;
        }
        for (int d = from; d <= to; d++)
        {
            int start = -1;
            for (int x = left - 3; x <= right + 4; x++)
            {
                int baseline = (int)MathF.Round(row.BaselineY(x));
                if (x <= right + 3 && ink[x, baseline + d]) { if (start < 0) start = x; continue; }
                int end = x - 1;
                if (start >= 0 && end - start + 1 >= 0.6f * xh && end - start + 1 <= 1.5f * xh)
                {
                    int b0 = (int)MathF.Round(row.BaselineY(start + 1)), b1 = (int)MathF.Round(row.BaselineY(end - 1));
                    // (the foot of a p hangs from its stem: ink that goes on up through the letter over the middle of the run)
                    int mid = (start + end) / 2, bm = (int)MathF.Round(row.BaselineY(mid)), stem = bm + d;
                    while (ink[mid, stem - 1]) stem--;
                    if (stem > bm - 0.5f * xh && Free(start + 1, b0 + d, b0) && Free(end - 1, b1 + d, b1) && !found.Any(f => f.Left <= end && f.Right >= start))
                        found.Add((start, end));
                }
                start = -1;
            }
        }
        return found;
    }

    /// <summary>The words of some chunks of a row as one line of text, with the place of every underlined vowel.</summary>
    private static PoemLine LineOf(PageInk ink, LyricRow row, string[] texts, List<int> chunks)
    {
        var text = new StringBuilder();
        var accents = new List<int>();
        for (int k = 0; k < chunks.Count; k++)
        {
            var chunk = row.Chunks[chunks[k]];
            string word = texts[chunks[k]];
            int start = text.Length;
            text.Append(word);
            foreach (var (left, right) in Strokes(ink, row, chunk.Left, chunk.Right))
            {
                float mid = (left + right) / 2f;
                if (mid < chunk.Left - 1 || mid > chunk.Right + 1) continue;
                // The letter over the stroke, by its place along the chunk; the stroke marks a vowel: the nearest one
                int guess = Math.Clamp((int)((mid - chunk.Left) / Math.Max(1, chunk.Right - chunk.Left + 1) * word.Length), 0, word.Length - 1);
                int vowel = Enumerable.Range(0, word.Length).Where(i => IsVowel(word[i])).DefaultIfEmpty(-1).MinBy(i => Math.Abs(i - guess));
                if (vowel >= 0 && Math.Abs(vowel - guess) <= 2) accents.Add(start + vowel);
            }
            if (k + 1 == chunks.Count) break;
            var after = row.Chunks[chunks[k + 1]];
            // (the stroke of an accent cuts its word in two chunks: they touch)
            bool joined = chunks[k + 1] == chunks[k] + 1 && after.Left - chunk.Right < 0.3f * row.XHeight;
            if (!joined) text.Append(' ');
        }
        return new PoemLine(text.ToString(), accents.Distinct().Order().ToList());
    }
}
