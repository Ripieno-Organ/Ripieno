namespace Ripieno.ScoreWriter.Lyrics;

/// <summary>A word heard while the music played, with the moment it began (ms from the start of the recording).</summary>
public readonly record struct HeardWord(string Word, double StartMs);

/// <summary>A note that takes a syllable, as the music plays it: when it starts and ends (ms) and its pitch.</summary>
public readonly record struct SungNote(double StartMs, double EndMs, int Midi);

/// <summary>
/// A note as the stanza meets it in the take: when it was sung (ms on the recording's clock), how clearly a new syllable
/// was attacked there (0 = the voice went on from the note before, 1 = a clear new attack, null = not heard), and whether
/// stanza 1 has a syllable there (null = no stanza 1 to follow).
/// </summary>
public readonly record struct NoteCue(double Ms, double? Attack = null, bool? FirstStanzaHas = null);

/// <summary>
/// The words of a stanza put on the notes (30 Nov 2026, user: «detta e lui parte a suonare e mentre canto lui scrive»;
/// 19 Dec 2026, user: «in fase di canto venga riconosciuto bene il posto esatto delle parole dette sulle note»).
/// <para><see cref="Align"/>: words sung over the music. The syllables keep their order; the first goes on the first note
/// (the note the stanza starts from); a note is left empty («_», a syllable held on it) or two words meet on one note
/// (synalepha, «glo-ria‿a») only where that fits the moments the words were sung, and the attacks heard in the voice,
/// better than what it costs. The lag between the recording and the notes (the program, the sound card, Whisper's own
/// habit) is measured from the words themselves, so a steady lag moves nothing.</para>
/// <para><see cref="LikeFirstStanza"/>: words dictated or pasted for another stanza, laid on the notes where stanza 1 has a
/// syllable; no time needed.</para>
/// </summary>
public static class SungLyrics
{
    /// <summary>Words sung over notes known only from the score: <paramref name="noteOnsetsMs"/> on the recording's clock.</summary>
    public static string Align(IReadOnlyList<double> noteOnsetsMs, IReadOnlyList<HeardWord> words) =>
        Align(noteOnsetsMs.Select(t => new NoteCue(t)).ToList(), words);

    /// <param name="notes">The notes that can take a syllable, in order, with their moments on the recording's clock.</param>
    /// <param name="words">The words heard, in order.</param>
    /// <param name="firstStanza">Stanza 1 as written, to cut the words as it sings them («Mio» whole); null = none.</param>
    public static string Align(IReadOnlyList<NoteCue> notes, IReadOnlyList<HeardWord> words, string? firstStanza = null)
    {
        var syllables = Syllables(words, firstStanza);
        if (notes.Count == 0 || syllables.Count == 0) return Join(syllables.Select(x => x.Piece));
        var costs = new Costs(notes);
        // The lag: first the first word on the first note, then the middle of what the words say once placed (a single
        // word heard wrong does not move it)
        double lag = syllables[0].StartMs is double t0 ? t0 - notes[0].Ms : 0;
        Placement placed = Place(notes, syllables, costs, lag);
        for (int round = 0; round < 3; round++)
        {
            var off = placed.Residuals(notes, syllables, lag);
            if (off.Count == 0) break;
            double better = lag + Median(off);
            if (Math.Abs(better - lag) < 5) break;
            lag = better;
            placed = Place(notes, syllables, costs, lag);
        }
        return placed.Text(syllables);
    }

    private sealed record Syllable(string Piece, double? StartMs, bool MayJoinBefore);

    /// <summary>The words cut into sung syllables; the first of each word carries its moment.</summary>
    private static List<Syllable> Syllables(IReadOnlyList<HeardWord> words, string? firstStanza)
    {
        var list = new List<Syllable>();
        foreach (var w in words)
        {
            var pieces = w.Word.Contains('-') ? Pieces(w.Word)
                : StanzaFit.Fit(w.Word, 0, firstStanza).Select(p => p.Continues ? p.Text + "-" : p.Text).ToList();
            if (pieces.Count == 0) continue;
            bool join = list.Count > 0 && !list[^1].Piece.EndsWith('-') && StanzaFit.CanElide(list[^1].Piece, pieces[0]);
            for (int k = 0; k < pieces.Count; k++) list.Add(new Syllable(pieces[k], k == 0 ? w.StartMs : null, k == 0 && join));
        }
        return list;
    }

    /// <summary>What each choice costs, in ms of distance: the scale is a typical note's length.</summary>
    private sealed class Costs
    {
        private readonly double[] _skip, _place;
        private readonly double[] _skipBefore;   // _skipBefore[x] = the cost of leaving notes 0..x-1 empty
        public readonly double Cap, Join;

        public Costs(IReadOnlyList<NoteCue> notes)
        {
            var gaps = notes.Zip(notes.Skip(1), (a, b) => b.Ms - a.Ms).Where(g => g > 0).Order().ToList();
            double note = gaps.Count == 0 ? 666 : gaps[gaps.Count / 2];
            double skip = 0.6 * note;
            // a time heard wrong by seconds weighs as one heard wrong by a note and a half: it cannot drag a whole line
            Cap = Math.Max(600, 1.5 * note);
            Join = 0.5 * skip;
            int n = notes.Count;
            _skip = new double[n];
            _place = new double[n];
            for (int j = 0; j < n; j++)
            {
                var c = notes[j];
                double leave = skip, put = 0;
                if (c.Attack is double a)
                {
                    // a note sung on without a new attack is a syllable held; a clear attack wants a syllable
                    leave *= 0.4 + 1.2 * a;
                    put += 0.5 * skip * (1 - a);
                }
                if (c.FirstStanzaHas is bool has)
                {
                    if (has) leave *= 1.3;
                    else { leave *= 0.3; put += 0.6 * skip; }
                }
                _skip[j] = leave;
                _place[j] = put;
            }
            _skipBefore = new double[n + 1];
            for (int j = 0; j < n; j++) _skipBefore[j + 1] = _skipBefore[j] + _skip[j];
        }

        public double Place(int j) => _place[j];
        /// <summary>Leaving empty every note strictly between <paramref name="from"/> and <paramref name="to"/>.</summary>
        public double SkipBetween(int from, int to) => _skipBefore[to] - _skipBefore[from + 1];
        public double SkipPrefix(int upTo) => _skipBefore[upTo];
        public double Distance(double? sung, double note) => sung is double t ? Math.Min(Cap, Math.Abs(note - t)) : 0;
    }

    private const int Joined = -2;

    /// <summary>
    /// The least cost placement: cost[i, j] with syllable i on note j; it came from syllable i-1 on an earlier note (the
    /// notes between left empty) or on the same note (two words joined). Syllable 0 is on note 0.
    /// </summary>
    private static Placement Place(IReadOnlyList<NoteCue> notes, List<Syllable> syllables, Costs costs, double lag)
    {
        int n = notes.Count, s = syllables.Count;
        var cost = new double[s, n];
        var from = new int[s, n];
        for (int i = 0; i < s; i++) for (int j = 0; j < n; j++) cost[i, j] = double.PositiveInfinity;
        cost[0, 0] = costs.Place(0) + costs.Distance(syllables[0].StartMs - lag, notes[0].Ms);
        for (int i = 1; i < s; i++)
        {
            var syl = syllables[i];
            double best = double.PositiveInfinity;   // min over k < j of cost[i-1, k] - SkipPrefix(k + 1)
            int bestK = -1;
            for (int j = 0; j < n; j++)
            {
                if (j > 0)
                {
                    double v = cost[i - 1, j - 1] - costs.SkipPrefix(j);
                    if (v < best) { best = v; bestK = j - 1; }
                }
                double here = costs.Distance(syl.StartMs - lag, notes[j].Ms);
                if (bestK >= 0)
                {
                    cost[i, j] = best + costs.SkipPrefix(j) + costs.Place(j) + here;
                    from[i, j] = bestK;
                }
                if (syl.MayJoinBefore && cost[i - 1, j] + costs.Join + here < cost[i, j])
                {
                    cost[i, j] = cost[i - 1, j] + costs.Join + here;
                    from[i, j] = Joined;
                }
            }
        }
        // the last syllable that finds a note (more syllables than notes: the rest after, the count tells), on the note
        // that costs least: the notes after it are not this stanza's
        int last = s - 1;
        while (last > 0 && Enumerable.Range(0, n).All(j => double.IsPositiveInfinity(cost[last, j]))) last--;
        int at = 0;
        for (int j = 1; j < n; j++) if (cost[last, j] < cost[last, at]) at = j;
        var noteOf = new int[last + 1];
        for (int i = last; i >= 0; i--)
        {
            noteOf[i] = at;
            if (i > 0 && from[i, at] != Joined) at = from[i, at];
        }
        return new Placement(noteOf);
    }

    private sealed class Placement(int[] noteOf)
    {
        /// <summary>How far each timed syllable was heard from its note, with the lag taken off.</summary>
        public List<double> Residuals(IReadOnlyList<NoteCue> notes, List<Syllable> syllables, double lag)
        {
            // the first word is on the first note by rule: it says nothing about the lag once others are there
            var list = new List<double>();
            for (int i = 1; i < noteOf.Length; i++)
                if (syllables[i].StartMs is double t) list.Add(t - lag - notes[noteOf[i]].Ms);
            return list;
        }

        public string Text(List<Syllable> syllables)
        {
            int count = noteOf.Length == 0 ? 0 : noteOf[^1] + 1;
            var slots = new string?[count];
            for (int i = 0; i < noteOf.Length; i++)
                slots[noteOf[i]] = slots[noteOf[i]] is { } before ? before + StanzaFit.Elision + syllables[i].Piece : syllables[i].Piece;
            return Join(slots.Select(x => x ?? "_").Concat(syllables.Skip(noteOf.Length).Select(x => x.Piece)));
        }
    }

    private static double Median(List<double> values)
    {
        var sorted = values.Order().ToList();
        return sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : (sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]) / 2;
    }

    /// <summary>
    /// The words of another stanza laid like stanza 1: <paramref name="model"/> says, note by note, whether stanza 1 has a
    /// syllable there; each syllable of <paramref name="text"/> takes the next such note, the others stay «_». Syllables
    /// left over go after the last note (the count shows it); missing ones leave the last notes empty.
    /// </summary>
    /// <param name="firstStanza">Stanza 1 as written, to fit the syllables as it does («Mio», «glo-ria‿a»); null = none.</param>
    public static string LikeFirstStanza(IReadOnlyList<bool> model, string text, string? firstStanza = null)
    {
        // A text already cut by hand keeps its cut; plain words are fitted to stanza 1's count of syllables
        var pieces = text.Contains('-')
            ? text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).SelectMany(Pieces).ToList()
            : StanzaFit.Fit(text, model.Count(x => x), firstStanza).Select(p => p.Continues ? p.Text + "-" : p.Text).ToList();
        var result = new List<string>();
        int next = 0;
        for (int j = 0; j < model.Count && next < pieces.Count; j++)
            result.Add(model[j] ? pieces[next++] : "_");
        result.AddRange(pieces.Skip(next));
        return Join(result);
    }

    /// <summary>A word cut into sung syllables, the hyphen kept on all but the last; a word already cut by hand stays as cut.</summary>
    private static List<string> Pieces(string word)
    {
        string cut = word.Contains('-') ? word : ItalianSyllables.HyphenateWord(word);
        var parts = cut.Split('-', StringSplitOptions.RemoveEmptyEntries);
        return parts.Select((p, k) => k < parts.Length - 1 ? p + "-" : p).ToList();
    }

    /// <summary>The pieces as «Testo cantato» writes them: a note without syllable inside a word is «_-» («pa-_-ce»).</summary>
    private static string Join(IEnumerable<string> pieces)
    {
        var text = new System.Text.StringBuilder();
        foreach (var piece in pieces)
        {
            bool inWord = text.Length > 0 && text[^1] == '-';
            text.Append(piece == "_" && inWord ? "_-" : piece.EndsWith('-') ? piece : piece + " ");
        }
        return text.ToString().TrimEnd();
    }
}
