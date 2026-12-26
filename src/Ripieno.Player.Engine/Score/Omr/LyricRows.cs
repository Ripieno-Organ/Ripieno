namespace Ripieno.Player.Engine.Score.Omr;

/// <summary>What follows a chunk of letters on its row, as the ink shows it.</summary>
internal enum ChunkLink
{
    /// <summary>A blank: the next chunk is another word.</summary>
    Space,
    /// <summary>A short stroke halfway up the letters: the word goes on.</summary>
    Hyphen,
    /// <summary>A long stroke on the baseline: the syllable is held, the word ends.</summary>
    Extension,
    /// <summary>A small arc under the letters, from this chunk to the next: both are sung on one note.</summary>
    Tie,
}

/// <summary>Letters printed together (a syllable, a short word) with their dots, accents and punctuation.</summary>
internal sealed class LyricChunk
{
    public List<InkBlob> Blobs { get; } = [];
    public int Left { get; set; } = int.MaxValue;
    public int Right { get; set; } = int.MinValue;
    public ChunkLink After { get; set; } = ChunkLink.Space;
    private readonly HashSet<InkBlob> _letters = [];

    public int Letters => _letters.Count;
    public float MidX => (Left + Right) / 2f;
    public bool IsLetter(InkBlob blob) => _letters.Contains(blob);

    public void Add(InkBlob blob, bool letter)
    {
        Blobs.Add(blob);
        Left = Math.Min(Left, blob.Left);
        Right = Math.Max(Right, blob.Right);
        if (letter) _letters.Add(blob);
    }
}

/// <summary>One printed line of words under a staff: where its baseline runs, how tall its small letters are, its chunks left to right.</summary>
internal sealed class LyricRow
{
    private readonly List<(float X, float Rel)> _baseline;

    public LyricRow(PageStaff staff, float baseline, float xHeight, List<(float X, float Rel)> points)
    {
        Staff = staff;
        Baseline = baseline;
        XHeight = xHeight;
        _baseline = points;
    }

    public PageStaff Staff { get; }
    /// <summary>The baseline, in pixels below the staff's last line (the row runs parallel to its staff).</summary>
    public float Baseline { get; }
    public float XHeight { get; }
    public List<LyricChunk> Chunks { get; } = [];
    /// <summary>How many pieces of ink stand on the baseline.</summary>
    public int Letters { get; init; }

    /// <summary>The baseline near <paramref name="x"/>, below the staff's last line: the median of the letters around (pages bend).</summary>
    public float BaselineRel(float x)
    {
        float reach = XHeight * 15;
        var near = _baseline.Where(p => Math.Abs(p.X - x) <= reach).Select(p => p.Rel).Order().ToList();
        return near.Count >= 3 ? near[near.Count / 2] : Baseline;
    }

    /// <summary>The baseline near <paramref name="x"/> in page pixels.</summary>
    public float BaselineY(float x) => Staff.BottomAt(x) + BaselineRel(x);
}

/// <summary>
/// The lines of words under a staff, found in the ink alone (10 Nov 2026, the user: one reader for every score, no word
/// written in the code). Under a staff the letters stand on baselines parallel to it: every baseline is a row (a stanza).
/// On a row each piece of ink is told by its shape and its height over the baseline: a letter, a dot or accent or
/// punctuation mark, a hyphen (short, flat, halfway up), an extension line (long, flat, on the baseline) or an elision
/// tie (an arc under the baseline). Letters closer than a word space make a chunk; the hyphen, line or tie after a chunk
/// says how it joins the next one. No language is assumed anywhere.
/// </summary>
internal static class LyricRows
{
    /// <param name="bottom">The lowest page row to look at in each column (the next staff, the next system, the page end).</param>
    public static List<LyricRow> Find(PageInk ink, PageStaff staff, int interline, int stemWidth, Func<int, int> bottom)
    {
        int margin = Math.Max(2, interline / 4);
        var strip = ink.Strip(staff.Left - 2 * interline, staff.Right + interline, x => (int)staff.BottomAt(x) + margin, bottom);
        float Rel(InkBlob b, int y) => y - staff.BottomAt(b.MidX);

        // Only the ink says what a piece is: what Audiveris made of the pieces around the words is not asked (it took a
        // «p» of the words for a dynamic, accents and hyphens for articulation marks)
        // ...and a piece of one or two pixels is dust of the scan
        var free = strip.Blobs.Where(b => !b.Cut && Math.Max(b.Width, b.Height) >= Math.Max(3, interline * 0.12f)).ToList();
        var letterLike = free.Where(b => b.Height >= interline * 0.35f && b.Height <= interline * 2.2f && b.Width <= interline * 3).ToList();
        if (letterLike.Count < 3) return [];

        // Baselines: where the feet of the letters gather
        int lowest = (int)letterLike.Max(b => Rel(b, b.Bottom)) + 3;
        var feet = new int[lowest + 3];
        foreach (var b in letterLike)
        {
            int r = (int)MathF.Round(Rel(b, b.Bottom));
            if (r >= 0 && r < feet.Length) feet[r]++;
        }
        int Around(int r) => Enumerable.Range(r - 2, 5).Where(i => i >= 0 && i < feet.Length).Sum(i => feet[i]);
        var baselines = new List<int>();
        int strongest = 0;
        var taken = new bool[feet.Length];
        while (true)
        {
            int best = -1, bestCount = 0;
            for (int r = 0; r < feet.Length; r++)
                if (!taken[r] && Around(r) > bestCount) { bestCount = Around(r); best = r; }
            if (best < 0 || bestCount < Math.Max(3, strongest / 5)) break;
            strongest = Math.Max(strongest, bestCount);
            baselines.Add(best);
            for (int r = Math.Max(0, best - interline); r <= Math.Min(feet.Length - 1, best + interline); r++) taken[r] = true;
        }
        // Between two rows of stanzas a third one may hold one short word only, the last syllable of its stanza
        // («mal?» between «mor.» and «tier.»): two letters standing on a line are a row there, or one piece as wide as
        // a word (the feet of small letters drawn on a screen run together)
        var weak = new List<int>();
        while (baselines.Count >= 2)
        {
            int best = -1, bestCount = 0;
            for (int r = baselines.Min() + 1; r < baselines.Max(); r++)
                if (!taken[r] && Around(r) > bestCount) { bestCount = Around(r); best = r; }
            if (best < 0) break;
            if (bestCount < 2 && !letterLike.Any(b => Math.Abs(Rel(b, b.Bottom) - best) <= 2 && b.Width >= interline * 1.5f))
            {
                for (int r = Math.Max(0, best - 2); r <= Math.Min(feet.Length - 1, best + 2); r++) taken[r] = true;
                continue;
            }
            baselines.Add(best);
            weak.Add(best);
            for (int r = Math.Max(0, best - interline); r <= Math.Min(feet.Length - 1, best + interline); r++) taken[r] = true;
        }
        baselines.Sort();

        PageLyrics.Trace?.Invoke($"  piedi (interlinea {interline}): {string.Join(" ", Enumerable.Range(0, feet.Length).Where(r => feet[r] > 0).Select(r => $"{r}:{feet[r]}"))}; righe a {string.Join(" ", baselines)}");
        var rows = new List<LyricRow>();
        foreach (int b0 in baselines)
        {
            var standing = letterLike.Where(b => Math.Abs(Rel(b, b.Bottom) - b0) <= Math.Max(2, interline * 0.2f)).ToList();
            if (standing.Count < (weak.Contains(b0) ? 1 : 3)) continue;
            // The height of the small letters: among the letters standing on the line, the low third of the tall-enough ones
            var heights = standing.Select(b => b.Height).Order().ToList();
            int tall = heights[heights.Count * 9 / 10];
            var real = heights.Where(h => h * 2 >= tall).ToList();
            float xHeight = real[real.Count * 3 / 10];
            rows.Add(new LyricRow(staff, b0, xHeight, standing.Select(b => (b.MidX, Rel(b, b.Bottom))).ToList()) { Letters = standing.Count });
        }

        var cut = strip.Blobs.Where(b => b.Cut).ToList();
        // The rows of the stanzas are printed in one size: a "row" of much smaller pieces is dots and commas hanging
        // between two rows, not words
        if (rows.Count > 0)
        {
            float usual = rows.MaxBy(r => r.Letters)!.XHeight;
            rows.RemoveAll(r => r.XHeight < usual * 0.6f);
        }
        foreach (var row in rows) Fill(row, free.Concat(Freed(ink, row, cut, stemWidth)).ToList(), rows);
        return rows.Where(r => r.Chunks.Count > 0).ToList();
    }

    /// <summary>
    /// The letters a note touches: a stem that comes up from the staff below and ends against the tail of a «p» makes one
    /// piece of ink with it, and that piece hangs from the staff. Every such piece is cut again inside the height of the
    /// row: what is left is the letter with the tip of the stem. A piece that leaves the row through a wide opening is a
    /// note head, and a narrow piece is the stem alone: neither is a letter.
    /// </summary>
    private static IEnumerable<InkBlob> Freed(PageInk ink, LyricRow row, List<InkBlob> cut, int stemWidth)
    {
        float xh = row.XHeight;
        int Top(int x) => (int)(row.BaselineY(x) - xh * 1.6f);
        int Bottom(int x) => (int)(row.BaselineY(x) + xh * 0.75f);
        foreach (var blob in cut)
        {
            if (blob.Bottom < Top((int)blob.MidX) - xh || blob.Top > Bottom((int)blob.MidX) + xh) continue;
            var inside = ink.Strip(blob.Left, blob.Right, Top, Bottom, blob.Has);
            foreach (var piece in inside.Blobs)
            {
                if (piece.Width < xh * 0.35f) continue;
                if (!piece.Cut) { yield return piece; continue; }
                // How wide it is where it leaves the row
                int opening = 0;
                for (int x = piece.Left; x <= piece.Right; x++)
                    if (piece.Has(x, Top(x)) || piece.Has(x, Bottom(x))) opening++;
                if (opening > 0 && opening <= xh * 0.3f) yield return WithoutStem(piece, stemWidth);
            }
        }
    }

    /// <summary>
    /// The letter without the stem that comes down on it: the rows at the top of the piece that are no wider than a note
    /// stem are left out (read with the letter, the tip of the stem passed for an accent: «tùm»).
    /// </summary>
    private static InkBlob WithoutStem(InkBlob piece, int stemWidth)
    {
        int top = piece.Top;
        for (; top < piece.Bottom; top++)
        {
            int first = -1, last = -1;
            for (int x = piece.Left; x <= piece.Right; x++)
                if (piece.Has(x, top)) { if (first < 0) first = x; last = x; }
            if (first >= 0 && last - first + 1 > stemWidth + 1) break;
        }
        if (top == piece.Top || top >= piece.Bottom) return piece;
        return Part(piece, piece.Left, piece.Right, top, piece.Bottom) ?? piece;
    }

    private enum Kind { None, Letter, Mark, Hyphen, Extension, Tie }

    /// <summary>Tells every piece of ink of the row and gathers the letters into chunks.</summary>
    private static void Fill(LyricRow row, List<InkBlob> free, List<LyricRow> rows)
    {
        float xh = row.XHeight;
        // Top and bottom of a blob over the row's baseline, in letter heights (negative = above the baseline)
        (float Top, float Bottom) Over(LyricRow r, InkBlob b)
        {
            float y = r.BaselineY(b.MidX);
            return ((b.Top - y) / r.XHeight, (b.Bottom + 1 - y) / r.XHeight);
        }
        // A flat arc hanging under a row is that row's tie, however near the letters of the row below it comes (a comma
        // over it pushes it down: «Si-gno-re,‿il», 14 Nov 2026)
        bool HangsUnder(LyricRow r, InkBlob b)
        {
            var (t, bt) = Over(r, b);
            return t > 0.05f && t <= 0.75f && bt <= 1.05f && b.Width >= r.XHeight * 0.9f && b.Width >= b.Height * 2;
        }
        bool Mine(InkBlob b)
        {
            if (HangsUnder(row, b)) return true;
            if (rows.Any(other => other != row && HangsUnder(other, b))) return false;
            var (t, bt) = Over(row, b);
            if (t < -2.2f || bt > 1.1f) return false;
            // Between two rows the blob belongs to the one whose letters it sits among
            float mine = Math.Abs((t + bt) / 2 + 0.5f);
            foreach (var other in rows)
            {
                if (other == row) continue;
                var (ot, ob) = Over(other, b);
                if (ot >= -2.2f && ob <= 1.1f && Math.Abs((ot + ob) / 2 + 0.5f) < mine) return false;
            }
            return true;
        }

        Kind Tell(InkBlob b)
        {
            var (t, bt) = Over(row, b);
            float h = b.Height / xh, w = b.Width / xh, mid = (t + bt) / 2;
            if (h > 2.4f) return Kind.None;                                   // a dynamic, a stem: taller than any letter
            bool flat = h <= 0.4f && b.Width >= b.Height * 1.5f;
            // A short flat stroke is a hyphen wherever the font sets it (a full stop is as tall as wide); a long one is a
            // hyphen clear of the baseline and an extension line lying on it
            if (flat && t >= -0.9f && bt <= 0.15f && (w < 0.9f || (bt <= -0.1f && w <= 1.6f))) return Kind.Hyphen;
            if (flat && bt > -0.1f && t <= 0.05f && w >= 0.9f) return Kind.Extension;
            // The elision tie hangs just under the baseline (the extension line lies on it); a slur of the staff below hangs lower
            if (t > 0.05f && t <= 0.4f && bt <= 0.85f && w >= 0.7f && b.Width >= b.Height * 1.5f) return Kind.Tie;
            bool stands = bt >= -0.3f && bt <= 0.75f || (t <= -1.2f && bt >= -0.5f);   // on the line, a tail under it, or «!» «?» over their dot
            if (stands && t <= -0.6f && h >= 0.6f) return Kind.Letter;
            // Dots, accents, commas, apostrophes and quotes are small; a wide curve over the letters is a slur of the music.
            // A speck wholly under the baseline is dirt of the scan, not a comma (which starts on the line): taken for a
            // full stop it cut «sto-ria» in «st» and «o» («Nunc dimittis», 10 Nov 2026)
            return h < 1.0f && w <= 1.0f && t <= 0.25f ? Kind.Mark : Kind.None;
        }

        free = free.SelectMany(b => Mine(b) ? WithoutJoinedTie(row, b).SelectMany(p => WithoutJoinedHyphens(row, p)) : [b]).ToList();
        var all = free.Where(Mine).Select(b => (Blob: b, Kind: Tell(b))).ToList();
        // The tie hangs lower when a comma stands where it would be: an arc under the usual place with a mark that comes
        // down to the baseline right over it is a tie too (without the mark it is a slur of the staff below)
        bool UnderAMark(InkBlob arc) => all.Any(m => m.Kind == Kind.Mark && Over(row, m.Blob).Bottom >= -0.05f && m.Blob.Right >= arc.Left && m.Blob.Left <= arc.Right);
        var told = all.Select(x => x.Kind == Kind.None && HangsUnder(row, x.Blob) && UnderAMark(x.Blob) ? (x.Blob, Kind: Kind.Tie) : x)
            .Where(x => x.Kind != Kind.None).OrderBy(x => x.Blob.Left).ToList();
        if (PageLyrics.Trace != null)
            foreach (var (b, k) in told.Where(x => x.Kind is not (Kind.Letter or Kind.Mark)))
                PageLyrics.Trace($"    {k} x {b.Left}..{b.Right} alto {Over(row, b).Top:0.00}..{Over(row, b).Bottom:0.00} largo {b.Width / xh:0.00}");
        // A letter-sized piece printed against a big piece that crosses the small letters of the row without being one of
        // them is part of the same sign («mf»: the «f» is taller than the letters and hangs under the baseline)
        bool Crosses(InkBlob b)
        {
            var (t, bt) = Over(row, b);
            return b.Height >= xh && Math.Min(bt, 0f) - Math.Max(t, -1f) >= 0.5f;
        }
        var own = told.Select(x => x.Blob).ToHashSet();
        var foreign = free.Where(b => !own.Contains(b) && Crosses(b)).ToList();
        told.RemoveAll(x => x.Kind is Kind.Letter or Kind.Mark && foreign.Any(f => x.Blob.Left - f.Right < xh * 0.3f && f.Left - x.Blob.Right < xh * 0.3f));
        var letters = told.Where(x => x.Kind == Kind.Letter).Select(x => x.Blob).ToList();
        if (letters.Count == 0) return;
        var strokes = told.Where(x => x.Kind is Kind.Hyphen or Kind.Extension).ToList();
        var ties = told.Where(x => x.Kind == Kind.Tie).Select(x => x.Blob).ToList();

        // A mark over or under a letter (the dot of an i, an accent) is part of it; one beside the letters (a comma, an
        // apostrophe, a quote) stands in the line like a letter
        bool OnLetter(InkBlob m) => letters.Any(l => Math.Min(m.Right, l.Right) - Math.Max(m.Left, l.Left) + 1 > m.Width / 2f);
        var marks = told.Where(x => x.Kind == Kind.Mark).Select(x => x.Blob).ToList();
        var inline = letters.Select(l => (Blob: l, Letter: true)).Concat(marks.Where(m => !OnLetter(m)).Select(m => (Blob: m, Letter: false)))
            .OrderBy(x => x.Blob.Left).ToList();

        // The blank between two letters of a word and the blank between two words: the gaps of the row fall in two heaps
        float space = WordSpace(inline, strokes.Select(s => s.Blob).ToList(), xh);
        PageLyrics.Trace?.Invoke($"  riga a {row.Baseline:0} sotto il rigo: lettere alte {xh:0}, spazio fra parole da {space:0.0} px, {letters.Count} lettere, {strokes.Count} tratti, {ties.Count} legature");

        // Two letters further apart than that are two words. Beside a punctuation mark the blank says less (a comma stands
        // off its word, a quote off its letter): only a blank as wide as a letter parts them there; but after a comma, a
        // full stop or a colon on the baseline the next letter always opens another word («heart,With»).
        var chunks = new List<LyricChunk>();
        (InkBlob Blob, bool Letter)? before = null;
        foreach (var (blob, isLetter) in inline)
        {
            var last = chunks.Count > 0 ? chunks[^1] : null;
            bool stroke = last != null && strokes.Any(s => s.Blob.MidX > last.Right && s.Blob.MidX < blob.Left);
            bool afterStop = before is { Letter: false } mark && isLetter && Over(row, mark.Blob).Bottom >= -0.2f && last!.Letters > 0;
            float limit = before is { Letter: true } && isLetter ? space : Math.Max(space, xh * 0.8f);
            if (last == null || stroke || afterStop || blob.Left - last.Right - 1 > limit) chunks.Add(last = new LyricChunk());
            last.Add(blob, isLetter);
            before = (blob, isLetter);
        }
        chunks = chunks.Where(c => c.Letters > 0).ToList();
        foreach (var m in marks.Where(OnLetter))
            chunks.MinBy(c => Math.Max(0, Math.Max(c.Left - m.Right, m.Left - c.Right)))!.Add(m, false);

        // A tie under one chunk: two words printed close; the chunk is split where the tie hangs
        foreach (var tie in ties)
        {
            int at = chunks.FindIndex(c => tie.Left >= c.Left - xh * 0.3f && tie.Right <= c.Right + xh * 0.3f && tie.MidX > c.Left && tie.MidX < c.Right);
            if (at < 0) continue;
            if (Split(chunks[at], tie, letters) is not { } halves) continue;
            chunks.RemoveAt(at);
            chunks.InsertRange(at, [halves.Left, halves.Right]);
        }

        for (int i = 0; i < chunks.Count; i++)
        {
            var c = chunks[i];
            int nextLeft = i + 1 < chunks.Count ? chunks[i + 1].Left : int.MaxValue;
            var between = strokes.Where(s => s.Blob.MidX > c.Right && s.Blob.MidX < nextLeft).ToList();
            if (i + 1 < chunks.Count && ties.Any(t => t.Left < nextLeft + xh * 0.5f && t.Right > c.Right - xh * 0.5f && t.MidX > c.Left && t.MidX < chunks[i + 1].Right
                // A tie comes to the next word: a line that stops well before it only holds the syllable («a-do-re-mus__ Do-mi-num», 24 Dec 2026)
                && t.Right > nextLeft - xh * 1.5f)
                && between.Count == 0) c.After = ChunkLink.Tie;
            else if (between.Any(s => s.Kind == Kind.Extension)) c.After = ChunkLink.Extension;
            else if (between.Count > 0) c.After = ChunkLink.Hyphen;
        }
        row.Chunks.AddRange(chunks);
    }

    /// <summary>
    /// A hyphen set tight touches the letters beside it and makes one piece of ink with them («cam-mi», «quan-do» in a
    /// narrow bar, 14 Nov 2026): the word then read as one syllable. Where a piece is, for a stretch of columns, only a
    /// thin stroke halfway up the letters, that stretch is the hyphen: the piece is given back as the letters on each
    /// side and the stroke between them. No letter has such a stretch (crossbars are at the top of the small letters,
    /// serifs on the baseline).
    /// </summary>
    private static IEnumerable<InkBlob> WithoutJoinedHyphens(LyricRow row, InkBlob blob)
    {
        float xh = row.XHeight;
        if (blob.Width < xh * 0.9f || blob.Height > xh * 2.4f) return [blob];
        float baseline = row.BaselineY(blob.MidX);
        int high = (int)MathF.Round(baseline - xh * 0.8f), low = (int)MathF.Round(baseline - xh * 0.12f);
        bool Stroke(int x)
        {
            int first = -1, last = -1;
            for (int y = blob.Top; y <= blob.Bottom; y++)
                if (blob.Has(x, y)) { if (first < 0) first = y; last = y; }
            return first >= high && last <= low && last - first + 1 <= xh * 0.35f;
        }
        InkBlob? Piece(int left, int right) => Part(blob, left, right, blob.Top, blob.Bottom);

        var pieces = new List<InkBlob>();
        int from = blob.Left;
        for (int x = blob.Left; x <= blob.Right; x++)
        {
            if (!Stroke(x)) continue;
            int end = x;
            while (end < blob.Right && Stroke(end + 1)) end++;
            int width = end - x + 1;
            bool letters = x > blob.Left || end < blob.Right;
            if (letters && width >= Math.Max(3, xh * 0.14f) && width <= xh * 1.3f)
            {
                if (x > from && Piece(from, x - 1) is { } before) pieces.Add(before);
                if (Piece(x, end) is { } hyphen) pieces.Add(hyphen);
                from = end + 1;
            }
            x = end;
        }
        if (pieces.Count == 0) return [blob];
        if (from <= blob.Right && Piece(from, blob.Right) is { } rest) pieces.Add(rest);
        return pieces;
    }

    /// <summary>The ink of a blob inside a box, with the box closed on it; null when there is none.</summary>
    private static InkBlob? Part(InkBlob blob, int left, int right, int top, int bottom)
    {
        int t = int.MaxValue, b = int.MinValue, l = int.MaxValue, r = int.MinValue, area = 0;
        for (int x = Math.Max(left, blob.Left); x <= Math.Min(right, blob.Right); x++)
            for (int y = Math.Max(top, blob.Top); y <= Math.Min(bottom, blob.Bottom); y++)
                if (blob.Has(x, y)) { area++; t = Math.Min(t, y); b = Math.Max(b, y); l = Math.Min(l, x); r = Math.Max(r, x); }
        return area == 0 ? null : blob with { Left = l, Right = r, Top = t, Bottom = b, Area = area };
    }

    /// <summary>
    /// An elision tie that touches what stands over it (the comma of «Si-gno-re,‿il», the tail of a letter) makes one
    /// piece of ink with it, and was no tie any more: the two words took a note each (14 Nov 2026). A piece that begins
    /// over the baseline and under it spreads into a flat arc much wider than what is above is given back in two: what
    /// stands on the line, and the tie.
    /// </summary>
    private static IEnumerable<InkBlob> WithoutJoinedTie(LyricRow row, InkBlob blob)
    {
        float xh = row.XHeight, baseline = row.BaselineY(blob.MidX);
        if (blob.Top > baseline + xh * 0.05f || blob.Bottom < baseline + xh * 0.3f || blob.Bottom > baseline + xh * 0.9f) return [blob];
        int cut = (int)MathF.Round(baseline + xh * 0.12f);
        if (Part(blob, blob.Left, blob.Right, blob.Top, cut - 1) is not { } over || Part(blob, blob.Left, blob.Right, cut, blob.Bottom) is not { } tie) return [blob];
        return tie.Width >= xh * 0.9f && tie.Width >= tie.Height * 2 && tie.Width >= over.Width * 1.6f ? [over, tie] : [blob];
    }

    /// <summary>The two halves of a chunk under whose middle a tie hangs: cut at the widest blank between letters under the tie.</summary>
    private static (LyricChunk Left, LyricChunk Right)? Split(LyricChunk chunk, InkBlob tie, List<InkBlob> letters)
    {
        var mine = chunk.Blobs.Where(letters.Contains).OrderBy(b => b.Left).ToList();
        int cut = -1, widest = int.MinValue, reach = mine[0].Right;
        for (int i = 1; i < mine.Count; i++)
        {
            int gap = mine[i].Left - reach;
            float middle = (mine[i].Left + reach) / 2f;
            if (middle > tie.Left && middle < tie.Right && gap > widest) { widest = gap; cut = i; }
            reach = Math.Max(reach, mine[i].Right);
        }
        if (cut < 0) return null;
        var (left, right) = Cut(chunk, (mine[cut].Left + mine.Take(cut).Max(b => b.Right)) / 2f);
        left.After = ChunkLink.Tie;
        return left.Letters > 0 && right.Letters > 0 ? (left, right) : null;
    }

    /// <summary>The blanks between the pieces of a chunk, left to right, each with the place to cut the chunk there.</summary>
    public static List<(int Gap, float At)> Blanks(LyricChunk chunk)
    {
        var result = new List<(int, float)>();
        var blobs = chunk.Blobs.OrderBy(b => b.Left).ToList();
        int reach = blobs[0].Right;
        foreach (var b in blobs.Skip(1))
        {
            if (b.Left > reach) result.Add((b.Left - reach - 1, (b.Left + reach) / 2f));
            reach = Math.Max(reach, b.Right);
        }
        return result;
    }

    /// <summary>The two halves of a chunk cut at <paramref name="at"/>: two words, the second keeps what followed the chunk.</summary>
    public static (LyricChunk Left, LyricChunk Right) Cut(LyricChunk chunk, float at)
    {
        var left = new LyricChunk();
        var right = new LyricChunk { After = chunk.After };
        foreach (var b in chunk.Blobs) (b.MidX < at ? left : right).Add(b, chunk.IsLetter(b));
        return (left, right);
    }

    /// <summary>
    /// The widest blank that still lies inside a word. The blanks between two letters with nothing drawn between them are
    /// sorted: the small ones (letters of a word) and the large ones (words) leave a jump between them, and the limit is
    /// set in the middle of the widest jump found where a word space can begin, between a seventh and four fifths of a
    /// letter height (a print with its letters set wide, drawn small on a screen, leaves half a letter height between
    /// «A» and «l»). It errs on the wide side: two words left together are parted later by the notes above them
    /// (<see cref="PageLyrics"/>), a word cut in two would take a note that is not its own.
    /// </summary>
    private static float WordSpace(List<(InkBlob Blob, bool Letter)> inline, List<InkBlob> strokes, float xh)
    {
        var gaps = new List<int>();
        for (int i = 1; i < inline.Count; i++)
        {
            var (a, b) = (inline[i - 1], inline[i]);
            if (a.Letter && b.Letter && !strokes.Any(s => s.MidX > a.Blob.Right && s.MidX < b.Blob.Left)) gaps.Add(Math.Max(0, b.Blob.Left - a.Blob.Right - 1));
        }
        gaps.Sort();
        PageLyrics.Trace?.Invoke($"  spazi: {string.Join(" ", gaps)}");
        float low = xh * 0.15f, high = xh * 0.8f, best = xh * 0.3f, jump = 0;
        for (int i = 1; i < gaps.Count; i++)
        {
            if (gaps[i] <= low) continue;
            if (gaps[i - 1] >= high) break;
            float a = Math.Max(gaps[i - 1], low), b = Math.Min(gaps[i], high);
            if (b - a > jump) { jump = b - a; best = (a + b) / 2; }
        }
        return best;
    }
}
