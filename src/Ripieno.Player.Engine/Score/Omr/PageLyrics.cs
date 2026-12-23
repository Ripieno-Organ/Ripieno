using System.Text;
using SkiaSharp;
// The rows of letters found at one staff of one system, with the notes of that staff
using FoundRows = (Ripieno.Player.Engine.Score.Omr.PageSheet Sheet, Ripieno.Player.Engine.Score.Omr.PageSystem System, int Staff, int Part, int StaffInPart,
    System.Collections.Generic.List<Ripieno.Player.Engine.Score.Omr.LyricRow> Rows, System.Collections.Generic.List<(Ripieno.Player.Engine.Score.StanzaWords.PageNote Place, float X)> Notes);

namespace Ripieno.Player.Engine.Score.Omr;

/// <summary>What the reading of the words did: the score with the words of the page, and what still needs an eye.</summary>
public sealed record LyricRefinement(byte[] Music, int SyllablesChanged, int SyllablesAdded, IReadOnlyList<string> Doubts);

/// <summary>
/// The words of a scanned hymn read from the page itself (10 Nov 2026, the user: one reader that holds for every score,
/// with the words, the hyphens and the ties as the book prints them, and no word or language rule written in the code).
/// Audiveris gives the music and its geometry only: staves, bars, where every note sits. The words are found in the ink
/// (<see cref="LyricRows"/>): the rows under the staff are the stanzas, top to bottom; on a row the letters printed
/// together are a chunk, and the ink after it says whether the word goes on (hyphen), ends on a held note (extension
/// line), is sung with the next one on the same note (tie) or simply ends (blank). PaddleOCR only names the letters:
/// each row is set again as a clean line of text (chunks side by side on one straight baseline, without hyphens, lines
/// and ties) and read once; every character comes back with its column, so it is known which chunk it belongs to.
/// Each chunk then goes under the note it is printed under: chunks and notes of a system are matched left to right.
/// </summary>
public static partial class PageLyrics
{
    private const char Elision = '‿';

    /// <summary>Line-by-line diagnostics for the test bench (ScoreFromPdf --pagina); null in the app.</summary>
    public static Action<string>? Trace { get; set; }

    /// <summary>A folder to draw every row as it is given to the recogniser (test bench); null in the app.</summary>
    public static string? DebugFolder { get; set; }

    /// <summary>A chunk or several tied chunks: what is sung on one note.</summary>
    internal sealed record Unit(float MidX, string Text, bool Continues, float Confidence);

    /// <summary>
    /// The words of <paramref name="music"/> read from its pages: <paramref name="sheets"/> say where staves, bars and note
    /// heads are (as Ripieno's own reader saw them), <paramref name="inkOf"/> gives the black-and-white page of a sheet number.
    /// </summary>
    internal static LyricRefinement Read(IReadOnlyList<PageSheet> sheets, Func<int, PageInk?> inkOf, byte[] music, PaddleOcr ocr,
        IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        var page = (Sheets: sheets, Ink: inkOf);
        var doubts = new List<string>();
        var before = StanzaWords.Read(music);

        // Under every staff, the rows of letters that sit under its notes: words to sing. A title, a stanza printed as a
        // poem under the music, the composer's name are rows of letters too, but their words do not stand under the notes.
        var singable = new Dictionary<(int Part, int Staff), IReadOnlyList<StanzaWords.PageNote>>();
        // Which bar of the page each bar of the file is
        var pageBars = page.Sheets.SelectMany(sh => sh.Systems.SelectMany(sy => sy.Bars.Select(b => (System: sy, b.Left, b.Right, sh.Interline)))).ToList();
        var barOf = AlignBars(pageBars.Select(b => (b.Right - b.Left) * 10f / b.Interline).ToList(), StanzaWords.MeasureWidths(music));
        var inks = page.Sheets.ToDictionary(sh => sh.Number, sh => page.Ink(sh.Number));
        // Words are printed under their staff; a book prints them over the system instead (the antiphons of «Nella casa
        // del Padre», 18 Nov 2026: no row under the notes anywhere; «Innalzate nei cieli», 20 Dec 2026: words over the right
        // hand of every system, and under them only «rit.» and «rall.» between the two staves and, by chance, a line of the
        // stanzas printed as a poem). So when the rows standing under the notes are in fewer than two systems the rows over
        // the systems are read too, and they are kept only when they put many more letters on notes (8 times, 20 at least)
        // than the rows under: a page with words under its staves stays as it was read, also when a part of its words is
        // over (refrain under and stanza over the system, 11 pages of the book: both readings lose something there).
        var stood = new HashSet<PageSystem>();   // the systems where a row stands under the notes of one of their staves
        List<FoundRows> RowsOf(bool over)
        {
        var found = new List<FoundRows>();
        foreach (var sheet in page.Sheets)
        {
            var ink = inks[sheet.Number];
            if (ink == null) { if (!over) doubts.Add(L.F("pagina {0}: manca l'immagine, le parole restano come nella prima lettura", sheet.Number)); continue; }
            for (int s = 0; s < sheet.Systems.Count; s++)
            {
                var system = sheet.Systems[s];
                var partIds = system.Staves.Select(x => x.Part).Distinct().ToList();
                for (int i = 0; i < (over ? 1 : system.Staves.Count); i++)
                {
                    var staff = system.Staves[i];
                    // Which part and staff of the file that is: parts in page order, staves counted inside their part
                    int part = partIds.IndexOf(staff.Part), staffInPart = system.Staves.Where(x => x.Part == staff.Part).ToList().IndexOf(staff) + 1;
                    if (!singable.TryGetValue((part, staffInPart), out var all)) singable[(part, staffInPart)] = all = StanzaWords.PageNotes(music, part, staffInPart);
                    // The notes of the staff, left to right, one per column: the file says how far into its bar each one is
                    // printed (to the left edge of its head), and the bar is on the page
                    var notes = all.Where(n => n.Measure < barOf.Length && barOf[n.Measure] >= 0 && pageBars[barOf[n.Measure]].System == system)
                        .Select(n => (Place: n, X: pageBars[barOf[n.Measure]].Left + (n.X + 6) * sheet.Interline / 10f))
                        .OrderBy(n => n.X).ToList();
                    var below = i + 1 < system.Staves.Count ? system.Staves[i + 1] : s + 1 < sheet.Systems.Count ? sheet.Systems[s + 1].Staves.FirstOrDefault() : null;
                    int deepest = sheet.Interline * 20;   // under the last staff of a page: as far as a few stanzas reach
                    Trace?.Invoke($"pagina {sheet.Number} sistema {system.Id} rigo {i + 1}");
                    var heads = system.Heads.Where(h => h.Staff == staff.Id).Select(h => h.X).ToList();
                    if (over)
                    {
                        // The rows over the first staff, measured from a line drawn parallel to it, above it: no higher
                        // than the system before, and never a row that does not stand over the notes
                        var above = s > 0 ? sheet.Systems[s - 1].Staves.LastOrDefault() : null;
                        float lift = sheet.Interline * 9;
                        if (above != null) lift = Math.Min(lift, staff.TopAt(staff.Left) - above.BottomAt(staff.Left) - sheet.Interline * 2);
                        lift = Math.Min(lift, staff.TopLine.Min(p => p.Y) - 1);
                        if (lift < sheet.Interline * 2) continue;
                        var line = staff.TopLine.Select(p => (p.X, p.Y - lift)).ToArray();
                        var raised = staff with { TopLine = line, BottomLine = line };
                        var overRows = LyricRows.Find(ink, raised, sheet.Interline, sheet.StemWidth, x => (int)(staff.TopAt(x) - Math.Max(2, sheet.Interline / 4)));
                        found.Add((sheet, system, i, part, staffInPart, overRows.Where(r => UnderNotes(r, heads)).ToList(), notes));
                        continue;
                    }
                    var rows = LyricRows.Find(ink, staff, sheet.Interline, sheet.StemWidth,
                        x => (int)(below == null ? Math.Min(staff.BottomAt(x) + deepest, ink.Height - 1) : below.TopAt(x) - Math.Max(2, sheet.Interline / 4)));
                    // Between two staves of a system the rows are words to sing; under its last staff there may also be a poem,
                    // a title, a footer: there a row must stand under the notes
                    bool inside = i + 1 < system.Staves.Count;
                    var kept = rows.Where(r =>
                    {
                        bool stands = UnderNotes(r, heads);
                        if (stands) stood.Add(system);
                        return stands || inside;
                    }).ToList();
                    found.Add((sheet, system, i, part, staffInPart, kept, notes));
                }
            }
        }
        return found;
        }

        // What the rows found say: every row read and each of its words put on its note
        (List<Block> Blocks, Dictionary<(int Staff, int Order), int> StanzaOf, Dictionary<(int Part, int Staff), List<StanzaWords.PageSyllable>> Syllables, List<string> Doubts, int Letters)
            Sung(List<FoundRows> found)
        {
        var doubts = new List<string>();
        var syllables = new Dictionary<(int Part, int Staff), List<StanzaWords.PageSyllable>>();
        int letters = 0;   // the letters that found their note
        // The words hang under the same staff in every system: the one that has words in the most systems (a poem printed
        // under the last system, a footer are under one system only), then the one with the most letters
        var systems = found.GroupBy(f => f.Staff).OrderByDescending(g => g.Count(f => f.Rows.Count > 0))
            .ThenByDescending(g => g.Sum(f => f.Rows.Sum(r => r.Chunks.Sum(c => c.Letters)))).FirstOrDefault()?.Where(f => f.Rows.Count > 0).ToList() ?? [];
        if (systems.Count == 0) return ([], [], syllables, doubts, 0);

        // A row printed between two staves is not always sung on the staff above it: the words of a melody that is in the
        // keyboard staff are printed over that staff, under the rows of the voice above («Symbolum '77», 14 Nov 2026: the
        // counter-melody with its two rows, then the row of the melody over the organ). Such a row has more words than the
        // staff above has notes, and stands over the notes of the staff below: it goes there, with the rows under it.
        var blocks = new List<Block>();
        foreach (var f in systems)
        {
            var below = found.FirstOrDefault(o => ReferenceEquals(o.System, f.System) && o.Staff == f.Staff + 1);
            int from = f.Rows.Count;
            if (below.Notes is { Count: > 0 })
                for (int r = 0; r < f.Rows.Count && from == f.Rows.Count; r++)
                    if (StandsOverTheStaffBelow(f.Rows[r], f.Notes.Select(n => n.X).ToList(), below.Notes.Select(n => n.X).ToList())) from = r;
            if (from > 0) blocks.Add(new Block(f.Sheet, f.System, f.Staff, f.Part, f.StaffInPart, f.Rows.Take(from).ToList(), f.Notes));
            if (from < f.Rows.Count) blocks.Add(new Block(f.Sheet, f.System, below.Staff, below.Part, below.StaffInPart, f.Rows.Skip(from).ToList(), below.Notes));
        }

        // Every row read: what is sung on each note, and the stanza number where one is printed
        var lines = new List<Line>();
        int done = 0, total = blocks.Sum(b => b.Rows.Count);
        foreach (var block in blocks)
        {
            var noteX = block.Notes.Select(n => n.X).ToList();
            for (int r = 0; r < block.Rows.Count; r++)
            {
                cancel.ThrowIfCancellationRequested();
                var row = block.Rows[r];
                string name = $"p{block.Sheet.Number}-s{block.System.Id}-g{block.Staff + 1}-r{r + 1}";
                var texts = ReadRow(row, ocr, name, noteX.Count > 0 ? noteX[0] : null);
                // Two words printed closer than the row's other words look like one chunk; then a note between its neighbours
                // stays bare. Such a chunk is cut at its widest blank when the notes say so, and the row is read again.
                while (SplitUnderNotes(row, texts.Text, noteX) is { } cut)
                {
                    Trace?.Invoke($"  «{texts.Text[cut]}» sta sotto due note: divisa");
                    texts = ReadRow(row, ocr, name, noteX.Count > 0 ? noteX[0] : null);
                }
                var units = Units(row, texts.Text, texts.Sure, block.System.Recited);
                progress?.Report((double)++done / total);
                Trace?.Invoke($"pagina {block.Sheet.Number} sistema {block.System.Id} rigo {block.Staff + 1} riga {r + 1}"
                    + $"{string.Concat(texts.Numbers.Select(n => $" [n. {n.Value}]"))}: {string.Join(" ", units.Select(u => u.Text + (u.Continues ? "-" : "")))}");
                lines.Add(new Line(block, r, row, units, texts.Numbers.Select(n => ((float)row.Chunks[n.Chunk].Left, n.Value)).ToList()));
            }
        }
        var stanzaOf = StanzaNumbers(lines.Select(l => (l.Block.Staff, l.Order, l.Numbers.Count > 0 ? l.Numbers[0].Value : 0)).ToList());

        foreach (var line in lines)
        {
            int stanza = stanzaOf[(line.Block.Staff, line.Order)];
            var notes = line.Block.Notes;
            var units = line.Units;
            if (!syllables.TryGetValue((line.Block.Part, line.Block.StaffInPart), out var onStaff)) syllables[(line.Block.Part, line.Block.StaffInPart)] = onStaff = [];
            // Words printed once before the stanza numbers («Cre-do in te, 2. Fi-glio…» with «4. Pa-dre…» under the
            // «2.») open every stanza whose row begins there
            var also = new List<int>();
            float shared = float.MinValue;
            if (units.Count > 0 && line.Numbers.FirstOrDefault(n => n.X > units[0].MidX) is { Value: > 0 } inside)
            {
                shared = inside.X;
                also = lines.Where(o => o != line && o.Block == line.Block && o.Units.Count > 0 && o.Units[0].MidX > shared - line.Row.XHeight)
                    .Select(o => stanzaOf[(o.Block.Staff, o.Order)]).ToList();
            }
            var placed = Place(units.Select(u => u.MidX).ToList(), notes.Select(n => n.X).ToList(), line.Row.XHeight);
            if (line.Block.System.Recited) (units, placed) = Recite(units, placed);
            for (int u = 0; u < units.Count; u++)
            {
                if (placed[u] < 0)
                {
                    doubts.Add(L.F("strofa {0}: «{1}» non trova la sua nota", stanza, units[u].Text));
                    // The syllable before it must not run into the next one written («or-» + «quan-to»)
                    if (u > 0 && placed[u - 1] >= 0 && onStaff.Count > 0) onStaff[^1] = onStaff[^1] with { Continues = false };
                    continue;
                }
                var place = notes[placed[u]].Place;
                if (units[u].MidX < shared)
                    foreach (int other in also) onStaff.Add(new StanzaWords.PageSyllable(place.Measure, place.Column, other, units[u].Text, units[u].Continues));
                onStaff.Add(new StanzaWords.PageSyllable(place.Measure, place.Column, stanza, units[u].Text, units[u].Continues));
                letters += units[u].Text.Count(char.IsLetter);
                if (units[u].Confidence < 0.4f) doubts.Add(L.F("strofa {0}: «{1}» letta con poca sicurezza, da controllare", stanza, units[u].Text));
            }
        }
        return (blocks, stanzaOf, syllables, doubts, letters);
        }

        var sung = Sung(RowsOf(false));
        if (stood.Count < Math.Min(2, page.Sheets.Sum(sh => sh.Systems.Count)) && RowsOf(true) is var rowsOver && rowsOver.Any(f => f.Rows.Count > 0))
        {
            var sungOver = Sung(rowsOver);
            Trace?.Invoke($"parole sopra i sistemi: {sungOver.Letters} lettere sulle note, sotto i righi {sung.Letters}");
            if (sungOver.Letters >= 20 && sungOver.Letters >= sung.Letters * 8) sung = sungOver;
        }
        doubts.AddRange(sung.Doubts);
        if (sung.Blocks.Count == 0) return new LyricRefinement(music, 0, 0, doubts);
        var syllables = sung.Syllables;
        ReadPoem(sung.Blocks, inks, ocr, syllables, sung.StanzaOf.Values.ToHashSet(), doubts, cancel);
        if (syllables.Values.All(s => s.Count == 0)) return new LyricRefinement(music, 0, 0, doubts);

        var (written, unplaced) = StanzaWords.WritePage(music, syllables.Select(s => (s.Key.Part, s.Key.Staff, (IReadOnlyList<StanzaWords.PageSyllable>)s.Value)).ToList());
        if (unplaced > 0) doubts.Add(L.F("{0} sillabe non hanno trovato la nota nel file", unplaced));
        var after = StanzaWords.Read(written);
        int changed = 0, added = 0;
        for (int s = 0; s < after.Count; s++)
        {
            var now = after[s].Replace("-", "- ").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var old = s < before.Count ? before[s].Replace("-", "- ").Split(' ', StringSplitOptions.RemoveEmptyEntries) : [];
            var had = old.ToHashSet(StringComparer.Ordinal);
            added += Math.Max(0, now.Count(w => w != StanzaWords.Blank) - old.Count(w => w != StanzaWords.Blank));
            changed += now.Count(w => w != StanzaWords.Blank && !had.Contains(w));
        }
        return new LyricRefinement(written, Math.Max(1, changed), added, doubts);
    }

    /// <summary>The rows of words sung on one staff of one system, top to bottom, with the notes of that staff.</summary>
    private sealed record Block(PageSheet Sheet, PageSystem System, int Staff, int Part, int StaffInPart, List<LyricRow> Rows,
        List<(StanzaWords.PageNote Place, float X)> Notes);

    /// <summary>A row as read: what is sung on each note, and the stanza numbers printed on it with where they stand.</summary>
    private sealed record Line(Block Block, int Order, LyricRow Row, List<Unit> Units, List<(float X, int Value)> Numbers);

    /// <summary>
    /// Whether a row printed between two staves is sung on the lower one: a quarter of its words or more find no note on
    /// the staff above, and the staff below has a note for (nearly) each of them. A row that fits the staff above stays
    /// there, however well it would also fit a keyboard staff full of notes.
    /// </summary>
    internal static bool StandsOverTheStaffBelow(LyricRow row, IReadOnlyList<float> above, IReadOnlyList<float> below)
    {
        var units = Units(row, row.Chunks.Select(_ => "x").ToList()).Select(u => u.MidX).ToList();
        if (units.Count < 4) return false;
        int lostAbove = Place(units, above, row.XHeight).Count(p => p < 0), lostBelow = Place(units, below, row.XHeight).Count(p => p < 0);
        Trace?.Invoke($"  riga a {row.Baseline:0}: {units.Count} pezzi, senza nota {lostAbove} sul rigo sopra, {lostBelow} sul rigo sotto");
        return lostAbove * 4 >= units.Count && lostBelow * 3 <= lostAbove;
    }

    /// <summary>
    /// The stanza of every row of every staff (rows counted top to bottom under their staff): the number printed before
    /// it in any system, else its place in the order, on the first number still free.
    /// </summary>
    /// <param name="rows">Each row read: its staff, its place under the staff (0 = first), the number printed on it (0 = none).</param>
    internal static Dictionary<(int Staff, int Order), int> StanzaNumbers(IReadOnlyList<(int Staff, int Order, int Printed)> rows)
    {
        var result = new Dictionary<(int, int), int>();
        foreach (var staff in rows.GroupBy(r => r.Staff))
        {
            var printed = new Dictionary<int, int>();
            foreach (var (_, order, number) in staff)
                if (number > 0 && !printed.ContainsKey(order) && !printed.ContainsValue(number)) printed[order] = number;
            var used = printed.Values.ToHashSet();
            foreach (int order in staff.Select(r => r.Order).Distinct().Order())
            {
                if (!printed.TryGetValue(order, out int stanza))
                {
                    stanza = order + 1;
                    while (!used.Add(stanza)) stanza++;
                }
                result[(staff.Key, order)] = stanza;
            }
        }
        return result;
    }

    /// <summary>
    /// Whether the chunks of a row stand under the notes of its staff: most of them have a note head right above their
    /// middle (the heads Audiveris saw on the page, whatever it made of their rhythm). The lines of a poem, a title, a
    /// name run on regardless of the notes above.
    /// </summary>
    private static bool UnderNotes(LyricRow row, IReadOnlyList<float> heads)
    {
        int under = row.Chunks.Count(c => heads.Any(n => Math.Abs(n - c.MidX) <= row.XHeight * 0.75f));
        Trace?.Invoke($"  riga a {row.Baseline:0}: {row.Chunks.Count} pezzi, {heads.Count} note, {under} sotto una nota");
        return row.Chunks.Count >= 2 && under * 5 >= row.Chunks.Count * 3;
    }

    /// <summary>
    /// The bar of the page each bar of the file is (-1 = none): both run in the same order and are as wide (the file keeps
    /// the width each bar had on the page), but the file may lack bars Audiveris could not write, and the pages may hold
    /// more than this file (two hymns on a page). The two runs are lined up by width.
    /// </summary>
    internal static int[] AlignBars(IReadOnlyList<float> page, IReadOnlyList<float> file)
    {
        int n = file.Count, m = page.Count;
        const float SkipPage = 1, SkipFile = 3;
        float Unlike(int i, int j) => file[i] <= 0 ? 0.5f : Math.Min(3, Math.Abs(file[i] - page[j]) / Math.Max(1, Math.Max(file[i], page[j])) * 10);
        var cost = new float[n + 1, m + 1];
        for (int i = 1; i <= n; i++) cost[i, 0] = cost[i - 1, 0] + SkipFile;
        for (int j = 1; j <= m; j++) cost[0, j] = cost[0, j - 1] + SkipPage;
        for (int i = 1; i <= n; i++)
            for (int j = 1; j <= m; j++)
                cost[i, j] = Math.Min(cost[i - 1, j - 1] + Unlike(i - 1, j - 1), Math.Min(cost[i, j - 1] + SkipPage, cost[i - 1, j] + SkipFile));
        var result = new int[n];
        Array.Fill(result, -1);
        for (int i = n, j = m; i > 0 && j > 0;)
        {
            if (cost[i, j] == cost[i - 1, j - 1] + Unlike(i - 1, j - 1)) { result[i - 1] = j - 1; i--; j--; }
            else if (cost[i, j] == cost[i, j - 1] + SkipPage) j--;
            else i--;
        }
        return result;
    }

    // ------------------------------------------------------------------ reading a row

    /// <summary>What may be printed under the notes: letters of the Latin alphabet with their accents, punctuation, and the stanza number.</summary>
    private static bool Printable(string c)
    {
        if (c.Length != 1) return false;
        char ch = c[0];
        if (ch == ' ' || char.IsAsciiDigit(ch)) return true;
        if (char.IsLetter(ch)) return ch < 0x250 || (ch >= 0x1E00 && ch < 0x1F00);
        return ".,;:!?'’‘\"“”«»()…".Contains(ch);
    }

    private static bool PrintableNoDigits(string c) => Printable(c) && !char.IsAsciiDigit(c[0]);

    private static bool OnlyNumber(string c) => c.Length == 1 && (char.IsAsciiDigit(c[0]) || c[0] is '.' or ')' or ' ');

    /// <summary>The row set as a clean line and read: the letters of each chunk (none for the stanza number) and how sure the reading is.</summary>
    /// <param name="firstNote">Where the first note of the system stands (its middle), to tell the stanza number printed before it.</param>
    private static (string[] Text, float[] Sure, List<(int Chunk, int Value)> Numbers) ReadRow(LyricRow row, PaddleOcr ocr, string name, float? firstNote)
    {
        var numbers = new List<(int Chunk, int Value)>();
        float xh = row.XHeight;
        int above = (int)MathF.Ceiling(xh * 1.85f), below = (int)MathF.Ceiling(xh * 0.65f), gap = (int)MathF.Ceiling(xh * 0.8f);
        int height = above + below, width = gap + row.Chunks.Sum(c => c.Right - c.Left + 1 + gap);
        var starts = new int[row.Chunks.Count];
        using var line = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        line.Erase(SKColors.White);
        int cursor = gap;
        for (int i = 0; i < row.Chunks.Count; i++)
        {
            var chunk = row.Chunks[i];
            starts[i] = cursor;
            int baseline = (int)MathF.Round(row.BaselineY(chunk.MidX));
            foreach (var blob in chunk.Blobs)
                for (int y = blob.Top; y <= blob.Bottom; y++)
                {
                    int ty = above + (y - baseline);
                    if (ty < 0 || ty >= height) continue;
                    for (int x = blob.Left; x <= blob.Right; x++)
                        if (blob.Has(x, y)) line.SetPixel(cursor + x - chunk.Left, ty, SKColors.Black);
                }
            cursor += chunk.Right - chunk.Left + 1 + gap;
        }
        if (DebugFolder != null)
        {
            Directory.CreateDirectory(DebugFolder);
            using var data = line.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(Path.Combine(DebugFolder, name + ".png"), data.ToArray());
        }

        (string[] Text, float[] Sure) Assign(IReadOnlyList<OcrChar> chars)
        {
            var text = Enumerable.Range(0, row.Chunks.Count).Select(_ => new StringBuilder()).ToArray();
            var sure = Enumerable.Repeat(1f, row.Chunks.Count).ToArray();
            foreach (var c in chars)
            {
                if (c.Text == " ") continue;
                int best = 0;
                float bestDistance = float.MaxValue;
                for (int i = 0; i < row.Chunks.Count; i++)
                {
                    float left = starts[i], right = starts[i] + row.Chunks[i].Right - row.Chunks[i].Left;
                    float d = c.X < left ? left - c.X : c.X > right ? c.X - right : 0;
                    if (d < bestDistance) { bestDistance = d; best = i; }
                }
                text[best].Append(c.Text);
                sure[best] = Math.Min(sure[best], c.Confidence);
            }
            return (text.Select(t => t.ToString()).ToArray(), sure);
        }

        var read = ocr.RecognizeLine(line, Printable);
        Trace?.Invoke($"  incerti: {string.Join(" ", read.Where(c => c.Confidence < 0.9f).Select(c => $"{c.Text}:{c.Confidence:0.00}"))}");
        var (texts, confidence) = Assign(read);
        Trace?.Invoke($"  letto: {string.Join(" | ", texts)}");
        // The number of the stanza opens the row («1.», sometimes printed against the first word: «2.Quan»): the first
        // chunk that reads as something. When it ends before the first note it is under no note: if it reads as a number
        // once only digits are allowed, it is the stanza number, whatever letter its «1» looked like («l.»)
        int lead = Array.FindIndex(texts, t => t.Length > 0);
        if (lead < 0) return (texts, confidence, numbers);
        if (firstNote is { } first && row.Chunks[lead].Right < first - xh * 0.5f && !texts[lead].Any(char.IsAsciiDigit))
        {
            var (digits, sure) = Assign(ocr.RecognizeLine(line, OnlyNumber));
            if (digits[lead].Any(char.IsAsciiDigit) && digits[lead].Length <= 3 && sure[lead] >= 0.5f) texts[lead] = digits[lead];
        }
        int number = 0;
        while (number < texts[lead].Length && char.IsAsciiDigit(texts[lead][number])) number++;
        if (number > 0 && int.TryParse(texts[lead][..number], out int opening)) numbers.Add((lead, opening));
        if (number > 0 && number < texts[lead].Length && texts[lead][number] is '.' or ')') number++;
        // A number with its dot standing alone further on is the number of the stanza too: the words before it are
        // printed once for several stanzas («Cre-do in te, 2. Fi-glio…»)
        for (int i = lead + 1; i < texts.Length; i++)
        {
            string t = texts[i];
            if (t.Length is < 2 or > 3 || t[^1] is not ('.' or ')') || !t[..^1].All(char.IsAsciiDigit)) continue;
            numbers.Add((i, int.Parse(t[..^1], System.Globalization.CultureInfo.InvariantCulture)));
            texts[i] = "";
        }
        // Nowhere else is there a digit under the notes, so a row that shows one is read again without digits: the
        // recogniser then says which letter it is
        string Words(int i) => i == lead ? texts[i][number..] : texts[i];
        if (Enumerable.Range(0, texts.Length).Any(i => Words(i).Any(char.IsAsciiDigit)))
        {
            var (again, sure) = Assign(ocr.RecognizeLine(line, PrintableNoDigits));
            for (int i = 0; i < texts.Length; i++)
                if (Words(i).Any(char.IsAsciiDigit))
                    (texts[i], confidence[i]) = (i == lead ? texts[i][..number] + again[i][Math.Min(number, again[i].Length)..] : again[i], sure[i]);
        }
        texts[lead] = texts[lead][number..];

        // Punctuation printed apart from its word («rò !”.») is no syllable: it closes the word before it, or opens the next one
        for (int i = 0; i < texts.Length; i++)
        {
            if (texts[i].Length == 0 || texts[i].Any(char.IsLetter)) continue;
            bool opens = texts[i].All(ch => ch is '"' or '“' or '«' or '(' or '‘' or '\'' or '¿' or '¡');
            if (opens && i + 1 < texts.Length) texts[i + 1] = texts[i] + texts[i + 1];
            else if (!opens && i > 0 && texts[i - 1].Length > 0) texts[i - 1] += texts[i];
            texts[i] = "";
        }
        for (int i = 0; i < texts.Length; i++) texts[i] = Typeset(texts[i]);
        return (texts, confidence, numbers);
    }

    /// <summary>The chunks sung together (tied) joined: what goes on each note. Chunks without letters (the stanza number) are left out.</summary>
    /// <remarks>
    /// In a psalm tone (<paramref name="recited"/>) there are no ties: the small stroke under a vowel marks the accent. It
    /// cuts the word in two chunks all the same: they are one word again, unless a blank as wide as one between words
    /// follows (the stroke under the last letter of a word).
    /// </remarks>
    private static List<Unit> Units(LyricRow row, IReadOnlyList<string> texts, IReadOnlyList<float>? sure = null, bool recited = false)
    {
        var units = new List<Unit>();
        for (int i = 0; i < row.Chunks.Count; i++)
        {
            int from = i;
            while (i + 1 < row.Chunks.Count && row.Chunks[i].After == ChunkLink.Tie
                && (!recited || row.Chunks[i + 1].Left - row.Chunks[i].Right < 0.3f * row.XHeight)) i++;
            var sung = Enumerable.Range(from, i - from + 1).Where(k => texts[k].Length > 0).ToList();
            if (sung.Count == 0) continue;
            // «f», «mp» printed before the first word are dynamics of the music: no syllable is without a vowel
            if (sung.Count == 1 && texts[sung[0]] is "f" or "ff" or "fff" or "p" or "pp" or "ppp" or "mf" or "mp" or "sf" or "sfz") continue;
            float left = row.Chunks[sung[0]].Left, right = row.Chunks[sung[^1]].Right;
            units.Add(new Unit((left + right) / 2, string.Join(recited ? "" : Elision.ToString(), sung.Select(k => texts[k])), row.Chunks[i].After == ChunkLink.Hyphen,
                sure == null ? 1 : sung.Min(k => sure[k])));
        }
        return units;
    }

    /// <summary>
    /// Cuts one chunk of the row in two when the notes show it holds two words: a note stays bare between two chunks, and
    /// one of them has inside a blank clearly wider than the blanks between the letters of the row. The cut that leaves the
    /// row best set under its notes is made. Returns the chunk cut, null when the row is fine as it is.
    /// </summary>
    private static int? SplitUnderNotes(LyricRow row, IReadOnlyList<string> texts, IReadOnlyList<float> notes)
    {
        (int Bare, float Cost) Judge(LyricRow candidate, IReadOnlyList<string> words)
        {
            var units = Units(candidate, words);
            var placed = Place(units.Select(u => u.MidX).ToList(), notes, candidate.XHeight);
            if (placed.Length == 0 || placed.Any(p => p < 0)) return (int.MaxValue, float.MaxValue);
            float cost = 0;
            for (int i = 0; i < placed.Length; i++) cost += Math.Abs(units[i].MidX - notes[placed[i]]);
            // Notes left bare after a syllable whose word goes on (a hyphen in the ink) are that syllable held over them:
            // they say nothing about a word run into another («vit-to — ria» over three notes, 10 Nov 2026)
            int bare = 0;
            for (int i = 1; i < placed.Length; i++)
                if (!units[i - 1].Continues) bare += placed[i] - placed[i - 1] - 1;
            return (bare, cost);
        }

        var now = Judge(row, texts);
        if (now.Bare is 0 or int.MaxValue) return null;
        // The blanks between letters of the row: nine in ten are no wider than this
        var blanks = row.Chunks.SelectMany(c => LyricRows.Blanks(c)).Select(b => b.Gap).Order().ToList();
        if (blanks.Count == 0) return null;
        float usual = blanks[Math.Min(blanks.Count - 1, blanks.Count * 9 / 10)];
        (int Chunk, float At, int Bare, float Cost)? best = null;
        for (int i = 0; i < row.Chunks.Count; i++)
        {
            if (texts[i].Length == 0) continue;
            // The blanks with letters on both sides (the blank before a full stop cuts no word): the widest one when it is
            // clearly a word space; in a narrow bar the words are set as close as the letters («la mia stra-da» printed
            // «miastra», 14 Nov 2026), and there any blank as wide as the usual ones will do when each half then stands
            // right under a note of its own, as syllables are printed
            var blanks0 = LyricRows.Blanks(row.Chunks[i]).Where(b => LyricRows.Cut(row.Chunks[i], b.At) is var (l, r) && l.Letters > 0 && r.Letters > 0).ToList();
            if (blanks0.Count == 0) continue;
            int widest = blanks0.Max(b => b.Gap);
            foreach (var blank in blanks0)
            {
                var (left, right) = LyricRows.Cut(row.Chunks[i], blank.At);
                bool clear = blank.Gap == widest && blank.Gap >= Math.Max(usual * 1.4f, usual + 2);
                bool centred = blank.Gap >= usual && UnderOwnNotes(left.MidX, right.MidX, notes, row.XHeight);
                if (!clear && !centred) continue;
                var trial = new LyricRow(row.Staff, row.Baseline, row.XHeight, []);
                trial.Chunks.AddRange(row.Chunks.Take(i).Append(left).Append(right).Concat(row.Chunks.Skip(i + 1)));
                var words = texts.Take(i).Append("x").Append("x").Concat(texts.Skip(i + 1)).ToList();
                var judged = Judge(trial, words);
                // Two halves each under its note need no bare note to prove them (the notes after a hyphen are not counted)
                bool better = judged.Bare < now.Bare || (centred && judged.Bare == now.Bare);
                if (better && (best == null || judged.Bare < best.Value.Bare || (judged.Bare == best.Value.Bare && judged.Cost < best.Value.Cost)))
                    best = (i, blank.At, judged.Bare, judged.Cost);
            }
        }
        if (best == null) return null;
        var halves = LyricRows.Cut(row.Chunks[best.Value.Chunk], best.Value.At);
        row.Chunks.RemoveAt(best.Value.Chunk);
        row.Chunks.InsertRange(best.Value.Chunk, [halves.Left, halves.Right]);
        return best.Value.Chunk;
    }

    /// <summary>Whether two pieces of a row stand each right under a note of its own (their middles within half a letter height or so of two different notes).</summary>
    internal static bool UnderOwnNotes(float left, float right, IReadOnlyList<float> notes, float xHeight)
    {
        int Near(float x)
        {
            int best = -1;
            for (int i = 0; i < notes.Count; i++)
                if (Math.Abs(notes[i] - x) <= xHeight * 0.7f &&(best < 0 || Math.Abs(notes[i] - x) < Math.Abs(notes[best] - x))) best = i;
            return best;
        }
        int a = Near(left), b = Near(right);
        return a >= 0 && b > a;
    }

    /// <summary>The recogniser prints straight quotes; a book prints curly ones, opening before the letters and closing after them.</summary>
    private static string Typeset(string text)
    {
        var sb = new StringBuilder(text.Length);
        bool letters = false;
        foreach (char ch in text)
        {
            sb.Append(ch switch { '"' => letters ? '”' : '“', '\'' => letters ? '’' : '‘', _ => ch });
            letters |= char.IsLetter(ch);
        }
        return sb.ToString();
    }

    // ------------------------------------------------------------------ under the notes

    /// <summary>
    /// A psalm tone has more syllables than notes: those that find no note are said on the note of the syllable before
    /// them (before the first note: on that note), as one text - syllables of a word run together, words are joined like
    /// an elision, so that every note still carries one piece of text.
    /// </summary>
    internal static (List<Unit> Units, int[] Placed) Recite(IReadOnlyList<Unit> units, int[] placed)
    {
        var said = new List<Unit>();
        var on = new List<int>();
        string lead = "";
        for (int u = 0; u < units.Count; u++)
        {
            var unit = units[u];
            if (placed[u] >= 0)
            {
                said.Add(unit with { Text = lead + unit.Text });
                on.Add(placed[u]);
                lead = "";
            }
            else if (said.Count > 0)
                said[^1] = said[^1] with
                {
                    Text = said[^1].Text + (said[^1].Continues ? "" : Elision.ToString()) + unit.Text, Continues = unit.Continues,
                    Confidence = Math.Min(said[^1].Confidence, unit.Confidence),
                };
            else lead += unit.Text + (unit.Continues ? "" : Elision.ToString());
        }
        return (said, on.ToArray());
    }

    /// <summary>
    /// The note of every unit: units and notes run left to right, each unit takes one note, notes may stay bare (held
    /// syllables, ties), and the whole row is set so that the units sit as close as possible to their notes. -1 = no note
    /// left for it.
    /// </summary>
    internal static int[] Place(IReadOnlyList<float> units, IReadOnlyList<float> notes, float xHeight)
    {
        int n = units.Count, m = notes.Count;
        const float Lost = 1000;
        var cost = new float[n + 1, m + 1];
        var step = new byte[n + 1, m + 1];   // 1 = note left bare, 2 = unit on note, 3 = unit without a note
        for (int i = 1; i <= n; i++) { cost[i, 0] = cost[i - 1, 0] + Lost; step[i, 0] = 3; }
        for (int j = 1; j <= m; j++) step[0, j] = 1;
        for (int i = 1; i <= n; i++)
            for (int j = 1; j <= m; j++)
            {
                float bare = cost[i, j - 1], on = cost[i - 1, j - 1] + Math.Abs(units[i - 1] - notes[j - 1]) / xHeight, lost = cost[i - 1, j] + Lost;
                (cost[i, j], step[i, j]) = on <= bare && on <= lost ? (on, (byte)2) : bare <= lost ? (bare, (byte)1) : (lost, (byte)3);
            }
        var result = new int[n];
        Array.Fill(result, -1);
        for (int i = n, j = m; i > 0;)
        {
            switch (step[i, j])
            {
                case 2: result[i - 1] = j - 1; i--; j--; break;
                case 1: j--; break;
                default: i--; break;
            }
        }
        return result;
    }
}
