using Ripieno.Player.Engine.Midi;

namespace Ripieno.Player.Engine.Liturgy;

/// <summary>
/// A canto laid out as the Mass will hear it: the sections cut from the written music and put one after the other in
/// the canto's order. <see cref="Song"/> holds every stanza (each one starting at <see cref="VerseStarts"/>), so the
/// hymn player turns the pages exactly where the organist said; the intro and the coda are separate songs.
/// </summary>
/// <param name="StanzaBreathSeconds">Silence between rounds chosen in the canto, at the written speed; null = the hymn player's usual breath.</param>
/// <param name="Shown">The introduction and the stanzas as one score (6 Nov 2026, user: the intro shown alone then a jump to
/// the stanza looked detached): what the stand draws; null without an introduction.</param>
/// <param name="Invent">The canto asks for the intonation Ripieno makes up (no <see cref="Intro"/> then).</param>
/// <param name="Parts">Where the kind of section changes in <see cref="Song"/> (stanza, refrain, interlude…), in order: the hymn
/// player says which one is playing, for the stops a part has of its own (<see cref="Canto.PartAt"/>).</param>
public sealed record CantoPerformance(MidiSong Song, IReadOnlyList<double> VerseStarts, MidiSong? Intro, MidiSong? Ending, double? StanzaBreathSeconds = null, MidiSong? Shown = null, bool Invent = false, double? PhraseBreathSeconds = null,
                                      IReadOnlyList<CantoPartStart>? Parts = null);

/// <summary>A section of kind <paramref name="Kind"/> begins at <paramref name="Seconds"/> of the laid-out song.</summary>
public readonly record struct CantoPartStart(double Seconds, CantoSectionKind Kind);

public static class CantoRender
{
    /// <summary>
    /// Lays out <paramref name="stanzas"/> stanzas of <paramref name="canto"/> over <paramref name="source"/>. Sections
    /// that do not exist are skipped; when no stanza has any music, the whole file is one stanza.
    /// </summary>
    public static CantoPerformance Render(MidiSong source, Canto canto, int stanzas) =>
        Render(source, canto, Enumerable.Range(1, Math.Max(1, stanzas)).ToList());

    /// <summary>
    /// Lays out the stanzas numbered in <paramref name="order"/> (1-based), one round each and in that order: the choir
    /// may skip a stanza (5 Nov 2026), so the second round can be stanza 3. <see cref="Canto.Before"/> goes before the first round.
    /// </summary>
    /// <param name="endInSong">
    /// An end with words («A-men») goes on in the song after the last round laid, so a score read from top to bottom shows it.
    /// False when more rounds are laid than will be sung (the Liturgia lays twelve for «Ancora una strofa»): there the end
    /// stays the <see cref="CantoPerformance.Ending"/> the player plays after the last stanza wanted (19 Dec 2026: laid
    /// after the twelfth round, the «A-men» was never heard with three stanzas).
    /// </param>
    public static CantoPerformance Render(MidiSong source, Canto canto, IReadOnlyList<int> order, bool endInSong = true)
    {
        var bars = new BarMap(source);
        var parts = new List<Part>();
        var verseStarts = new List<long>();
        long at = 0;
        if (order.Count == 0) order = [1];
        for (int round = 0; round < order.Count; round++)
        {
            int k = Math.Max(1, order[round]);
            // The choir breathes between one stanza and the next (10 Nov 2026, user: «il respiro fra una strofa e l'altra ci
            // deve essere, non deve attaccare»); inside a round, after the refrain, the canto goes on in time as before
            if (parts.Count > 0) at += StanzaBreath(source, bars, canto.BreathBeforeStanza, parts);
            long unitStart = at;
            CantoSectionKind? previous = null;
            var names = round == 0 ? canto.Before.Concat(canto.Round) : canto.Round;
            foreach (string name in names)
                if (canto.SectionFor(name, k) is { } section && Range(section, bars) is { } r)
                {
                    // Between a stanza and the refrain, both ways: the silence chosen in the canto (5 Nov 2026), else the music
                    // stays in time but the choir breathes (4 Dec 2026, user: «rimaneva come prima ma fai fare comunque un
                    // respiro tra la strofa e il ritornello»): the last held notes give up the breath; tied notes go on
                    if (parts.Count > 0 && previous == CantoSectionKind.Strofa && section.Kind == CantoSectionKind.Ritornello)
                        at += SectionBreath(source, bars, canto.BreathBeforeRefrain, parts);
                    else if (parts.Count > 0 && previous == CantoSectionKind.Ritornello && section.Kind == CantoSectionKind.Strofa)
                        at += SectionBreath(source, bars, canto.BreathBeforeStanza ?? 0, parts);
                    previous = section.Kind;
                    // A stanza written out on its own ("Strofa 2") or a refrain carries its own words; a stanza sung again on the same notes does not
                    bool own = section.Kind != CantoSectionKind.Strofa || !string.Equals(section.Name, name, StringComparison.OrdinalIgnoreCase);
                    foreach (var (from, to) in Played(source, r.From, r.To))
                    {
                        parts.Add(new Part(from, to, at, k, section.Kind, own));
                        at += to - from;
                    }
                }
            if (at > unitStart) verseStarts.Add(unitStart);
        }
        // 15 Nov 2026, user (Ave Maria Sequeri): an end with words («A-men») is sung, not a closing of the organ alone: it goes
        // on in the song, so the score scrolls and shows its words; a coda with no words stays the organ's closing below
        // 21 Dec 2026, user (same canto with a «Coda 1» of one bar without words and the «A-men» as «Coda 2»): each coda is
        // judged by itself. Before, one coda without words made the sung Amen an organ closing too, played off the score.
        // Every part a name stands for («Coda 1», «Coda 2»), as Sequence lays the organ's own closing
        var closing = canto.After.SelectMany(canto.SectionsNamed).ToList();
        if (endInSong && parts.Count > 0 && !canto.MusicOnly)
        {
            var lyricTicks = source.Events.Where(e => e.Kind == MidiSongEventKind.Lyric && !string.IsNullOrWhiteSpace(e.Text)).Select(e => e.Tick).ToList();
            foreach (var section in closing.ToList())
            {
                if (Range(section, bars) is not { } range || !lyricTicks.Any(t => t >= range.From && t < range.To)) continue;
                closing.Remove(section);
                foreach (var (from, to) in Played(source, range.From, range.To))
                {
                    parts.Add(new Part(from, to, at, 1, section.Kind, true));
                    at += to - from;
                }
            }
        }
        if (verseStarts.Count == 0)
        {
            parts.Add(new Part(0, bars.TickAt(bars.Count + 1), 0, 1, CantoSectionKind.Strofa, true));
            verseStarts.Add(0);
        }
        var song = Assemble(source, parts, !canto.MusicOnly);
        var starts = verseStarts.Select(t => song.SecondsAt(t)).ToList();
        var kinds = new List<CantoPartStart>();
        foreach (var p in parts)
            if (kinds.Count == 0 || kinds[^1].Kind != p.Kind) kinds.Add(new CantoPartStart(song.SecondsAt(p.At), p.Kind));

        var attack = canto.EffectiveAttack;
        var intro = attack switch
        {
            CantoAttack.Introduzione => Sequence(source, bars, canto, canto.Intro is { } i ? [i] : []),
            CantoAttack.Battute => FirstBars(source, bars, canto, canto.AttackBars),
            _ => null,
        };
        var coda = Sequence(source, bars, canto, closing);
        double? breath = canto.BreathBeforeStanza is { } b ? source.SecondsAt(Beats(bars, 0, b)) - source.SecondsAt(0) : null;
        return new CantoPerformance(song, starts, intro, coda, breath, intro != null ? Join(intro, song) : null, attack == CantoAttack.Inventato, canto.PhraseBreathSeconds, kinds);
    }

    /// <summary>
    /// The music the organ accompanies from, before it is laid out: a band arrangement reduced to two hands and the pedal
    /// (<paramref name="reduce"/> null = when it looks like one), an organ piece («Solo musica») cleaned of its octave
    /// copies and played as written. The ONE rule for the Liturgia (<c>OrganSession.BuildHymn</c>) and «Prove».
    /// </summary>
    public static (MidiSong Song, bool Reduced) ForOrgan(MidiSong song, Canto? canto, bool? reduce = null)
    {
        bool organPiece = canto?.MusicOnly == true;
        bool reduced = !organPiece && (reduce ?? OrganReduction.LooksLikeArrangement(song));
        if (reduced) song = OrganReduction.Reduce(song);
        if (organPiece) song = OrganPiece.Clean(song);
        return (song, reduced);
    }

    /// <summary>
    /// The written score once, every bar where it is written (19 Dec 2026, «Prove»: the choice stays by bars), accompanied
    /// as in the Liturgia: the chord held over a phrase-end rest but for the breath, and where a stanza meets the refrain
    /// the held notes give up <see cref="UsualStanzaBreath"/> - always in time, no silence is added (the bars would move).
    /// Written repeats are not played twice. A rest that ends the score is held too: a rehearsal goes on or starts again.
    /// </summary>
    public static MidiSong Written(MidiSong source, Canto? canto)
    {
        var bars = new BarMap(source);
        long end = Math.Max(bars.TickAt(bars.Count + 1), source.Events.Count > 0 ? source.Events[^1].Tick : 0);
        // Where a stanza and the refrain touch, in the written order
        var ranges = (canto?.Sections ?? []).Where(s => s.Kind is CantoSectionKind.Strofa or CantoSectionKind.Ritornello)
            .Select(s => (s.Kind, Range: Range(s, bars))).Where(x => x.Range != null).Select(x => (x.Kind, x.Range!.Value.From, x.Range.Value.To)).ToList();
        var cuts = ranges.Where(a => a.To > 0 && a.To < end && ranges.Any(b => b.From == a.To && b.Kind != a.Kind)).Select(a => a.To).Distinct().Order().ToList();
        var parts = new List<Part>();
        long at = 0;
        foreach (long cut in cuts.Append(end))
        {
            if (cut <= at) continue;
            if (parts.Count > 0) SectionBreath(source, bars, 0, parts);
            parts.Add(new Part(at, cut, at, 1, CantoSectionKind.Strofa, true));
            at = cut;
        }
        return Assemble(source, parts, canto?.MusicOnly != true, restAtEndIsBreath: true);
    }

    /// <summary>
    /// The first <paramref name="count"/> bars of the first stanza as the introduction (7 Nov 2026, user: often the first
    /// or the first two bars are enough), from where the stanza starts (an upbeat included), never past its end.
    /// </summary>
    private static MidiSong? FirstBars(MidiSong source, BarMap bars, Canto canto, int count)
    {
        var first = canto.Before.Concat(canto.Round).Select(n => canto.SectionFor(n, 1)).FirstOrDefault(s => Range(s, bars) != null);
        if (first == null || Range(first, bars) is not { } r) return null;
        long to = Math.Min(r.To, bars.TickAt(first.FromBar + Math.Max(1, count), first.FromBeat));
        return to > r.From ? Assemble(source, [new Part(r.From, to, 0, 1, CantoSectionKind.Introduzione, false)], !canto.MusicOnly) : null;
    }

    /// <summary>
    /// The words of every stanza the canto holds, in order (5 Nov 2026: the organist reads them on the stand and chooses
    /// which ones the choir sings): the stanza's own line under the notes ("1. Guarda…", "2. Che possiamo…"), or the words
    /// of a stanza written out on its own ("Strofa 2"). The refrain is not repeated in them. Empty when the canto has no
    /// stanza or no words.
    /// </summary>
    public static IReadOnlyList<string> StanzaTexts(MidiSong source, Canto canto)
    {
        string? name = canto.Before.Concat(canto.Round).FirstOrDefault(n => canto.SectionFor(n, 1)?.Kind == CantoSectionKind.Strofa);
        if (name == null) return [];
        var bars = new BarMap(source);
        var lyrics = source.Events.Where(e => e.Kind == MidiSongEventKind.Lyric).ToList();
        if (lyrics.Count == 0) return [];
        int written = canto.SectionsNamed(name).Count;
        int lines = canto.SectionsNamed(name).Select(s => Range(s, bars)).Where(r => r != null)
            .Select(r => lyrics.Where(e => e.Tick >= r!.Value.From && e.Tick < r.Value.To).Select(e => e.Data1).DefaultIfEmpty(0).Max())
            .DefaultIfEmpty(0).Max();
        var texts = new List<string>();
        for (int k = 1; k <= Math.Max(written, lines); k++)
        {
            if (Range(canto.SectionFor(name, k), bars) is not { } r) break;
            var inside = lyrics.Where(e => e.Tick >= r.From && e.Tick < r.To).ToList();
            var own = inside.Where(e => e.Data1 == k).ToList();
            if (own.Count == 0 && k <= written && written > 1) own = inside.Where(e => e.Data1 <= 1).ToList();
            // A choir in parts has the words under every voice: read one voice, the one with the most syllables
            if (own.Select(e => e.Track).Distinct().Count() > 1)
            {
                int voice = own.GroupBy(e => e.Track).OrderByDescending(g => g.Count()).First().Key;
                own = own.Where(e => e.Track == voice).ToList();
            }
            string text = System.Text.RegularExpressions.Regex.Replace(string.Concat(own.Select(e => e.Text)), @"\s+", " ").Trim();
            texts.Add(System.Text.RegularExpressions.Regex.Replace(text, @"(\p{L})- (?=\p{L})", "$1"));   // "a- mati" read from the PDF
        }
        // 8 Nov 2026, user (Alleluia irlandese): the chords written under the notes («Fa Dom Sib Mib Sol m») were read as a second
        // stanza and the Liturgia offered to choose it. A line of chords at the end is not a stanza.
        while (texts.Count > 0 && IsChordLine(texts[^1])) texts.RemoveAt(texts.Count - 1);
        return texts.All(t => t.Length == 0) ? [] : texts;
    }

    private static readonly System.Text.RegularExpressions.Regex ChordWord = new(
        @"^(?:(?:Do|Re|Mi|Fa|Sol|La|Si|[A-G])[#♯b♭]?(?:m|min|maj|dim|aug|sus|add)?\d*(?:/(?:Do|Re|Mi|Fa|Sol|La|Si|[A-G])[#♯b♭]?)?|m|min|maj|dim|aug|sus\d*|\d+|[_\-–—.,]+)$",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// A line of chord symbols (Italian «Fa Dom Sib Sol m» or lettered «C Am F G7», placeholders «_» allowed) and not words:
    /// at least two chords and nothing else on the line.
    /// </summary>
    public static bool IsChordLine(string text)
    {
        var words = text.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 2 || !words.All(w => ChordWord.IsMatch(w))) return false;
        return words.Count(w => w.Length > 0 && char.IsUpper(w[0])) >= 2;
    }

    /// <summary>
    /// <paramref name="second"/> right after <paramref name="first"/>, as one song (both cut from the same file, so the
    /// tracks match): the score of the introduction followed by the stanzas. Only drawn, never played.
    /// </summary>
    public static MidiSong Join(MidiSong first, MidiSong second)
    {
        long shift = first.Events.Count > 0 ? first.Events[^1].Tick : 0;
        var events = new List<MidiSongEvent>(first.Events.Count + second.Events.Count);
        var song = new MidiSong
        {
            Events = events, TrackNames = first.TrackNames.Count >= second.TrackNames.Count ? first.TrackNames : second.TrackNames,
            Division = first.Division,
            Tempos = Dedupe(first.Tempos.Concat(second.Tempos.Select(t => (t.Tick + shift, t.MicrosPerQuarter))).ToList()),
            TimeSignatures = first.TimeSignatures.Concat(second.TimeSignatures.Select(m => m with { Tick = m.Tick + shift })).ToList(),
            KeySignatures = first.KeySignatures.Concat(second.KeySignatures.Select(k => k with { Tick = k.Tick + shift })).ToList(),
            BarStarts = first.BarStarts.Concat(second.BarStarts.Select(b => b + shift)).Distinct().ToList(),
        };
        foreach (var e in first.Events) if (e.Kind != MidiSongEventKind.Marker) events.Add(e with { Seconds = song.SecondsAt(e.Tick) });
        foreach (var e in second.Events) events.Add(e with { Tick = e.Tick + shift, Seconds = song.SecondsAt(e.Tick + shift) });
        double introSeconds = song.SecondsAt(shift);
        song.Sections = first.Sections.Concat(second.Sections.Select(s => (introSeconds + s.Seconds, s.Label))).ToList();
        return song;
    }

    /// <summary>The named sections one after the other (each name may stand for several numbered parts), or null when none exists.</summary>
    private static MidiSong? Sequence(MidiSong source, BarMap bars, Canto canto, IEnumerable<string> names) =>
        Sequence(source, bars, canto, names.SelectMany(canto.SectionsNamed).ToList());

    /// <summary>The same for the sections themselves, in this order (the codas not sung in the song).</summary>
    private static MidiSong? Sequence(MidiSong source, BarMap bars, Canto canto, IReadOnlyList<CantoSection> sections)
    {
        var parts = new List<Part>();
        long at = 0;
        foreach (var s in sections)
            if (Range(s, bars) is { } r)
            {
                foreach (var (from, to) in Played(source, r.From, r.To))
                {
                    parts.Add(new Part(from, to, at, 1, s.Kind, true));
                    at += to - from;
                }
            }
        return parts.Count > 0 ? Assemble(source, parts, !canto.MusicOnly) : null;
    }

    /// <summary>
    /// The piece [from, to) as it is played: a written repeat inside it (|: :|) twice (14 Nov 2026, user: «questo ultimo rigo non vuol
    /// dire che si ripete 2 volte?»). The bars stay as written; only the playing goes back. The second time the first ending
    /// «1.» is left out (19 Nov 2026).
    /// </summary>
    private static List<(long From, long To)> Played(MidiSong source, long from, long to)
    {
        var pieces = new List<(long From, long To)>();
        long at = from;
        foreach (var (a, b) in source.Repeats.Where(x => x.From >= from && x.To <= to && x.To > x.From).OrderBy(x => x.From))
        {
            if (a < at) continue;
            pieces.Add((at, b));
            // The second time leaves out the first ending «1.»: it goes on from after the repeat sign
            long again = source.FirstEndings.Where(e => e.To == b && e.From > a).Select(e => e.From).DefaultIfEmpty(b).Min();
            pieces.Add((a, again));
            at = b;
        }
        if (to > at) pieces.Add((at, to));
        return pieces;
    }

    /// <summary>A piece of the source [From, To) placed at <paramref name="At"/> of the new song, sung as stanza <paramref name="Stanza"/>.</summary>
    /// <param name="Hold">Ticks the notes sounding at the part's end go on past it (into the time before the next stanza);
    /// negative = they stop that much before it, a breath in time (never before half of their own length).</param>
    private readonly record struct Part(long From, long To, long At, int Stanza, CantoSectionKind Kind, bool OwnWords, long Hold = 0);

    /// <summary>Beats of breath (silence) before a stanza when the canto does not set it.</summary>
    public const double UsualStanzaBreath = 0.5;

    /// <summary>Beats between a stanza ending on a held note and the next one: the last note goes on, then the breath.</summary>
    public const double StanzaGap = 1;

    /// <summary>
    /// The time before the next stanza after the last of <paramref name="parts"/>, in ticks (10 Nov 2026, user: «il tempo
    /// dell'ultima battuta ci stava, era solo troppo vuoto»). A stanza ending on a held note gets one beat more, the held
    /// notes going on through it but for the breath (the canto's own, else half a beat); a stanza ending on a written rest
    /// already breathes, so it gets only the breath the canto asks for. The last part is changed to hold its notes.
    /// </summary>
    private static long StanzaBreath(MidiSong source, BarMap bars, double? chosen, List<Part> parts)
    {
        var before = parts[^1];
        long at = before.To > 0 ? before.To - 1 : 0;
        bool held = EndsHeld(source, before.From, before.To, bars.BeatLength(at));
        long breath = Beats(bars, at, chosen ?? (held ? UsualStanzaBreath : 0));
        long gap = held ? Math.Max(breath, Beats(bars, at, StanzaGap)) : breath;
        if (held) parts[^1] = before with { Hold = gap - breath };
        return gap;
    }

    /// <summary>
    /// The time added between a stanza and the refrain inside a round, in ticks: the <paramref name="chosen"/> beats of
    /// silence when the canto sets them; otherwise none, and the notes held to the end of the last part stop
    /// <see cref="UsualStanzaBreath"/> early so the choir breathes in time (4 Dec 2026). A note tied over into the next
    /// section, or a part ending on a written rest, is left as written.
    /// </summary>
    private static long SectionBreath(MidiSong source, BarMap bars, double chosen, List<Part> parts)
    {
        var before = parts[^1];
        long at = before.To > 0 ? before.To - 1 : 0;
        if (chosen > 0) return Beats(bars, at, chosen);
        if (TiedOver(source, before.From, before.To) || !EndsHeld(source, before.From, before.To, bars.BeatLength(at))) return 0;
        parts[^1] = before with { Hold = -Beats(bars, at, UsualStanzaBreath) };
        return 0;
    }

    /// <summary>Whether a note struck in [from, to) is still sounding after <paramref name="to"/>: tied into what follows.</summary>
    private static bool TiedOver(MidiSong source, long from, long to)
    {
        var open = new Dictionary<(int Track, int Channel, int Pitch), int>();
        foreach (var e in source.Events)
        {
            if (e.Tick > to) break;
            var key = (e.Track, e.Channel, e.Data1);
            if (e.Kind == MidiSongEventKind.NoteOn && e.Data2 > 0)
            {
                if (e.Tick >= from && e.Tick < to) open[key] = open.GetValueOrDefault(key) + 1;
            }
            else if (e.Kind is MidiSongEventKind.NoteOff or MidiSongEventKind.NoteOn && open.GetValueOrDefault(key) > 0) open[key]--;
        }
        return open.Values.Any(n => n > 0);
    }

    /// <summary>Whether a note struck in [from, to) still sounds at <paramref name="to"/> (a sixteenth of a beat allowed).</summary>
    private static bool EndsHeld(MidiSong source, long from, long to, long beat)
    {
        var open = new Dictionary<(int Track, int Channel, int Pitch), int>();
        long lastEnd = long.MinValue;
        foreach (var e in source.Events)
        {
            if (e.Tick > to) break;
            var key = (e.Track, e.Channel, e.Data1);
            if (e.Kind == MidiSongEventKind.NoteOn && e.Data2 > 0)
            {
                if (e.Tick >= from && e.Tick < to) open[key] = open.GetValueOrDefault(key) + 1;
            }
            else if (e.Kind is MidiSongEventKind.NoteOff or MidiSongEventKind.NoteOn && open.GetValueOrDefault(key) > 0)
            {
                open[key]--;
                lastEnd = Math.Max(lastEnd, e.Tick);
            }
        }
        return open.Values.Any(n => n > 0) || lastEnd >= to - beat / 16;
    }

    /// <summary>Ticks of <paramref name="beats"/> beats (halves allowed) at <paramref name="tick"/>.</summary>
    private static long Beats(BarMap bars, long tick, double beats) => beats <= 0 ? 0 : (long)Math.Round(beats * bars.BeatLength(tick));

    private static (long From, long To)? Range(CantoSection? s, BarMap bars)
    {
        if (s == null) return null;
        var (from, to) = CantoEdit.Span(s, bars);   // the one owner of a section's place
        return to > from ? (from, to) : null;
    }

    /// <summary>
    /// The new song from its parts. A note is taken when it starts inside a part and is cut at the part's end; the
    /// controllers in force at the start of a part (volume, expression) are sent again there, so a cut never leaves
    /// a section louder or softer than written. Markers are dropped: the canto, not the file, says where verses are.
    /// </summary>
    /// <summary>
    /// Syllables of the first line that every stanza sings (19 Nov 2026, user: an imported hymn had the refrain's words only
    /// in the first stanza). A refrain printed once under the first stanza has words on line 1 only: there, where no other
    /// line has a syllable in the same bar on the same side, the line-1 words belong to every stanza. Only when the source
    /// has more than one line at all. Keyed by tick and track.
    /// </summary>
    private static HashSet<(long Tick, int Track)> SharedFirstLine(MidiSong source, List<long> barStarts)
    {
        var lyrics = source.Events.Where(e => e.Kind == MidiSongEventKind.Lyric && !string.IsNullOrWhiteSpace(e.Text) && e.Data1 >= 1).ToList();
        var shared = new HashSet<(long, int)>();
        if (!lyrics.Any(e => e.Data1 > 1)) return shared;
        int BarOf(long tick) { int i = barStarts.BinarySearch(tick); return i >= 0 ? i : ~i - 1; }
        var others = lyrics.Where(e => e.Data1 > 1).GroupBy(e => BarOf(e.Tick)).ToDictionary(g => g.Key, g => g.Select(e => e.Tick).ToList());
        foreach (var e in lyrics.Where(e => e.Data1 == 1))
        {
            // A bar where a stanza ends and the refrain begins (or the other way round) keeps the syllables on the refrain's side
            if (!others.TryGetValue(BarOf(e.Tick), out var ticks) || ticks.All(t => t < e.Tick) || ticks.All(t => t > e.Tick))
                shared.Add((e.Tick, e.Track));
        }
        return shared;
    }

    private static MidiSong Assemble(MidiSong source, IReadOnlyList<Part> parts, bool breatheAtRests = false, bool restAtEndIsBreath = false)
    {
        var raw = new List<(long Tick, int Order, MidiSongEvent Event)>();
        var tempos = new List<(long Tick, int MicrosPerQuarter)>();
        var meters = new List<MidiTimeSignature>();
        var keys = new List<MidiKeySignature>();
        var barStarts = new List<long>();
        var map = new BarMap(source);
        var sourceBars = Enumerable.Range(1, map.Count).Select(b => map.TickAt(b)).ToList();
        var shared = SharedFirstLine(source, sourceBars);
        // Notes still sounding at the end of a part that the next part continues without a cut (Introduzione 1 then
        // Introduzione 2, bar after bar): a chord tied over the bar line goes on instead of falling silent (6 Nov 2026)
        var carried = new Dictionary<(int Track, int Channel, int Pitch), int>();
        for (int index = 0; index < parts.Count; index++)
        {
            var p = parts[index];
            long Shift(long tick) => p.At + tick - p.From;
            tempos.Add((p.At, TempoAt(source, p.From)));
            tempos.AddRange(source.Tempos.Where(t => t.Tick > p.From && t.Tick < p.To).Select(t => (Shift(t.Tick), t.MicrosPerQuarter)));
            var meter = source.TimeSignatures.LastOrDefault(m => m.Tick <= p.From);
            if (meter.Beats > 0) meters.Add(meter with { Tick = p.At });
            meters.AddRange(source.TimeSignatures.Where(m => m.Tick > p.From && m.Tick < p.To).Select(m => m with { Tick = Shift(m.Tick) }));
            var key = source.KeySignatures.LastOrDefault(k => k.Tick <= p.From);
            if (key != default) keys.Add(key with { Tick = p.At });
            keys.AddRange(source.KeySignatures.Where(k => k.Tick > p.From && k.Tick < p.To).Select(k => k with { Tick = Shift(k.Tick) }));
            barStarts.AddRange(sourceBars.Where(t => t >= p.From && t < p.To).Select(Shift));

            var controllers = new Dictionary<(int Track, int Channel, int Controller), MidiSongEvent>();
            var open = carried;
            carried = new Dictionary<(int Track, int Channel, int Pitch), int>();
            int first = raw.Count, carriedIn = open.Values.Sum();
            bool lyricsOfStanza = source.Events.Any(e => e.Kind == MidiSongEventKind.Lyric && e.Tick >= p.From && e.Tick < p.To && e.Data1 == p.Stanza);
            foreach (var e in source.Events)
            {
                if (e.Tick >= p.To) break;
                if (e.Tick < p.From)
                {
                    // What is in force when the part begins; the channel messages (120-127: all sound off, all notes off)
                    // are orders of their moment, not a state: carried on, they cut the notes held over from the part before
                    if (e.Kind == MidiSongEventKind.Controller && e.Data1 < 120) controllers[(e.Track, e.Channel, e.Data1)] = e;
                    continue;
                }
                switch (e.Kind)
                {
                    case MidiSongEventKind.NoteOn:
                        var noteKey = (e.Track, e.Channel, e.Data1);
                        open[noteKey] = open.GetValueOrDefault(noteKey) + 1;
                        raw.Add((Shift(e.Tick), 2, e));
                        break;
                    case MidiSongEventKind.NoteOff:
                        var offKey = (e.Track, e.Channel, e.Data1);
                        // Only the end of a note that started inside the part: one held over the cut was never struck here
                        if (open.GetValueOrDefault(offKey) <= 0) break;
                        open[offKey]--;
                        raw.Add((Shift(e.Tick), 0, e));
                        break;
                    case MidiSongEventKind.Controller:
                    case MidiSongEventKind.StopChange:
                        raw.Add((Shift(e.Tick), 1, e));
                        break;
                    case MidiSongEventKind.Lyric:
                        // The words of this stanza; words with no stanza number (karaoke) always; when the stanza has no line of its
                        // own here, the first line written under the notes if they are this part's own words (a refrain, a written-out stanza)
                        bool keep = e.Data1 == 0 || e.Data1 == p.Stanza || (!lyricsOfStanza && p.OwnWords && e.Data1 == 1)
                                    || (e.Data1 == 1 && p.Stanza > 1 && shared.Contains((e.Tick, e.Track)));
                        // One line under the notes: laid out in time, each stanza's words already stand under its own notes
                        if (keep) raw.Add((Shift(e.Tick), 3, e with { Data1 = 1 }));
                        break;
                }
            }
            if (breatheAtRests) HoldOverPhraseRests(raw, first, carriedIn, p, map, followed: restAtEndIsBreath || index + 1 < parts.Count);
            // Before the part's own events: a controller written on the part's very first tick must win over the one carried in
            raw.InsertRange(first, controllers.Values.Select(c => (p.At, 1, c)));
            long end = p.At + p.To - p.From;
            if (p.Hold >= 0 && index + 1 < parts.Count && parts[index + 1].From == p.To && parts[index + 1].At == end)
            {
                foreach (var (noteKey, count) in open) if (count > 0) carried[noteKey] = count;
                continue;
            }
            foreach (var ((track, channel, pitch), count) in open)
                for (int i = 0; i < count; i++)
                {
                    long off = end + p.Hold;
                    if (p.Hold < 0)
                    {
                        // A breath taken from the note: never more than half of it, so it is always heard
                        long struck = raw.Skip(first).Where(x => x.Order == 2 && x.Event.Track == track && x.Event.Channel == channel && x.Event.Data1 == pitch)
                            .Select(x => x.Tick).DefaultIfEmpty(p.At).Max();
                        off = Math.Max(off, struck + (end - struck) / 2);
                    }
                    raw.Add((off, 0, new MidiSongEvent(0, MidiSongEventKind.NoteOff, channel, pitch, 0, track)));
                }
        }

        // The song lasts to the end of its last bar, not to its last note: an introduction hands over to the first stanza in time
        if (parts.Count > 0)
            raw.Add((parts.Max(p => p.At + p.To - p.From), 5, new MidiSongEvent(0, MidiSongEventKind.Marker, 0, 0, 0, 0, "")));
        var events = new List<MidiSongEvent>(raw.Count);
        var song = new MidiSong
        {
            Events = events, TrackNames = source.TrackNames, Division = source.Division,
            Tempos = Dedupe(tempos), TimeSignatures = meters, KeySignatures = keys, BarStarts = barStarts.Distinct().ToList(),
        };
        foreach (var (tick, _, e) in raw.OrderBy(x => x.Tick).ThenBy(x => x.Order))
            events.Add(e with { Seconds = song.SecondsAt(tick), Tick = tick });
        song.Sections = Labels(song, parts);
        return song;
    }

    /// <summary>Longest silence of every voice, in beats, that is a phrase-end breath and not a written pause to keep.</summary>
    public const double PhraseRestBeats = 2;

    /// <summary>
    /// Shortest silence of every voice, in beats, held over (2 Dec 2026, user, «Al tuo santo altar»: a quaver + crotchet
    /// rest was held almost to the next bar, «non è come è scritto»): an organist releases with the singers on a short rest
    /// and only shortens a long one, so rests under two beats are played as written.
    /// </summary>
    public const double PhraseRestMinBeats = 2;

    /// <summary>
    /// A rest of every voice at the end of a phrase is the choir's breath, not a hole (11 Nov 2026, user on «Nunc dimittis
    /// gloria a te», a half rest after every line: «la nota dovrebbe essere lunga fino alla battuta successiva, c'è giusto un
    /// respiro»). Where all the notes of the part stop together and nothing sounds for <see cref="PhraseRestMinBeats"/> to
    /// <see cref="PhraseRestBeats"/> beats (shorter rests are played as written, 2 Dec 2026), the notes that stopped go on up to the next ones, but for the breath. The
    /// written end stays in the song for the score (<see cref="MidiSong.WrittenEnd"/>), the player releases them
    /// <see cref="MidiSongPlayer.HeldBreathSeconds"/> before the later note-off (<see cref="MidiSong.PlayedEnd"/>, at the next notes), in
    /// real time: the breath does not shorten when the hymn goes faster or has a quick tempo (11 Nov 2026, user). Only the notes of this part (raw from <paramref name="first"/>), placed at <paramref name="p"/>.At. A rest that ends the part counts
    /// when another part follows (<paramref name="followed"/>): the next stanza comes in after the breath.
    /// </summary>
    private static void HoldOverPhraseRests(List<(long Tick, int Order, MidiSongEvent Event)> raw, int first, int carriedIn, Part p, BarMap map, bool followed)
    {
        var notes = Enumerable.Range(first, raw.Count - first)
            .Where(i => raw[i].Event.Kind is MidiSongEventKind.NoteOn or MidiSongEventKind.NoteOff)
            .OrderBy(i => raw[i].Tick).ThenBy(i => raw[i].Order).ToList();
        int sounding = carriedIn;
        var held = new List<(long Tick, int Order, MidiSongEvent Event)>();
        long partEnd = p.At + p.To - p.From;
        for (int n = 0; n < notes.Count; n++)
        {
            var (tick, _, e) = raw[notes[n]];
            sounding += e.Kind == MidiSongEventKind.NoteOn ? 1 : -1;
            if (sounding > 0 || e.Kind == MidiSongEventKind.NoteOn) continue;
            // The rest closing a stanza that another part follows (the next stanza) is a breath too
            long next = n + 1 < notes.Count ? raw[notes[n + 1]].Tick : followed ? partEnd : tick;
            if (next <= tick) continue;   // more notes at the same tick: not silent yet
            long beat = map.BeatLength(tick - p.At + p.From);
            long silence = next - tick;
            if (beat <= 0 || silence < PhraseRestMinBeats * beat - beat / 16 || silence > PhraseRestBeats * beat + beat / 16) continue;
            // Every note that stopped here, a sixteenth of a beat earlier allowed (a chord released a little unevenly)
            for (int k = n; k >= 0 && raw[notes[k]].Tick >= tick - beat / 16; k--)
            {
                var (offTick, order, off) = raw[notes[k]];
                if (off.Kind != MidiSongEventKind.NoteOff) continue;
                raw[notes[k]] = (offTick, order, off with { Text = MidiSong.WrittenEnd });
                held.Add((next, 0, off with { Text = MidiSong.PlayedEnd }));
            }
        }
        raw.AddRange(held);
    }

    /// <summary>
    /// The names written under the score where each section begins (6 Nov 2026, user: the stand must show intro, stanza
    /// and refrain): parts of one section in a row get one name (Introduzione 1 + 2 = «Introduzione»). A single stanza
    /// (listening from a bar) gets none.
    /// </summary>
    private static List<(double Seconds, string Label)> Labels(MidiSong song, IReadOnlyList<Part> parts)
    {
        var labels = new List<(double, string)>();
        if (parts.Count == 1 && parts[0].Kind == CantoSectionKind.Strofa) return labels;
        string? previous = null;
        foreach (var p in parts)
        {
            string label = p.Kind switch
            {
                CantoSectionKind.Strofa => L.F("Strofa {0}", p.Stanza),
                CantoSectionKind.Ritornello => L.T("Ritornello"),
                CantoSectionKind.Interludio => L.T("Interludio"),
                CantoSectionKind.Coda => L.T("Coda"),
                _ => L.T("Introduzione"),
            };
            if (label != previous) labels.Add((song.SecondsAt(p.At), label));
            previous = label;
        }
        return labels;
    }

    private static int TempoAt(MidiSong song, long tick)
    {
        int micros = 500_000;
        foreach (var (t, m) in song.Tempos)
        {
            if (t > tick) break;
            micros = m;
        }
        return micros;
    }

    /// <summary>One tempo per tick (the last wins), in order.</summary>
    private static List<(long Tick, int MicrosPerQuarter)> Dedupe(List<(long Tick, int MicrosPerQuarter)> tempos) =>
        tempos.GroupBy(t => t.Tick).Select(g => g.Last()).OrderBy(t => t.Tick).ToList();
}
