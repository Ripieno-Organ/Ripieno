using Ripieno.Player.Engine.Midi;

namespace Ripieno.Player.Engine.Liturgy;

/// <summary>
/// What the canto editor does to a canto: marks bars as a section, clears them, moves a section's start by a beat (the
/// upbeat), sets the order switches, and makes the first draft of a hymn that has no canto yet from what Ripieno
/// guesses. Sections never overlap; two sections of the same kind are numbered in the order they are written
/// ("Strofa 1", "Strofa 2"), while the order lists always use the plain name ("Strofa").
/// </summary>
public static class CantoEdit
{
    public static string BaseName(CantoSectionKind kind) => kind.ToString();

    /// <summary>A section's place in the music, in ticks [From, To).</summary>
    public static (long From, long To) Span(CantoSection s, BarMap bars) =>
        (bars.TickAt(s.FromBar, s.FromBeat), s.ToBeat <= 0 ? bars.TickAt(s.ToBar + 1) : bars.TickAt(s.ToBar, s.ToBeat));

    /// <summary>The section sounding at a tick, or null.</summary>
    public static CantoSection? SectionAt(Canto canto, BarMap bars, long tick) =>
        canto.Sections.FirstOrDefault(s => Span(s, bars) is var (from, to) && tick >= from && tick < to);

    /// <summary>The first draft: the verses Ripieno finds in the file, each a stanza; bars before the first note an introduction is not guessed.</summary>
    public static Canto Guess(MidiSong song, string file = "")
    {
        var bars = new BarMap(song);
        var canto = new Canto { File = file };
        var starts = VerseFinder.Find(song).Select(s => TickNear(song, s)).Distinct().OrderBy(t => t).ToList();
        if (starts.Count == 0 || starts[0] > 0) starts.Insert(0, 0);
        long end = bars.TickAt(bars.Count + 1);
        MergeShortSections(starts, end, bars);
        for (int i = 0; i < starts.Count; i++)
        {
            long to = i + 1 < starts.Count ? starts[i + 1] : end;
            if (to > starts[i]) Place(canto, bars, starts[i], to, CantoSectionKind.Strofa);
        }
        Tidy(canto);
        return canto;
    }

    /// <summary>
    /// A stanza is never a scrap (5 Nov 2026: a draft made bar 1 alone "Strofa 1"): a part shorter than two bars, or than a
    /// third of the longest, joins its neighbour, the one before it or, for the first, the one after.
    /// </summary>
    internal static void MergeShortSections(List<long> starts, long end, BarMap bars)
    {
        while (starts.Count > 1)
        {
            long Length(int i) => (i + 1 < starts.Count ? starts[i + 1] : end) - starts[i];
            long longest = Enumerable.Range(0, starts.Count).Max(Length);
            int shortest = Enumerable.Range(0, starts.Count).MinBy(Length);
            long len = Length(shortest);
            int barsLong = bars.At(starts[shortest] + len - 1).Bar - bars.At(starts[shortest]).Bar + 1;
            if (barsLong >= 2 && len * 3 >= longest) break;
            starts.RemoveAt(shortest == 0 ? 1 : shortest);
        }
    }

    /// <summary>Bars <paramref name="fromBar"/>..<paramref name="toBar"/> (whole bars) become a section of <paramref name="kind"/>.</summary>
    public static void Mark(Canto canto, BarMap bars, int fromBar, int toBar, CantoSectionKind kind)
    {
        (fromBar, toBar) = (Math.Min(fromBar, toBar), Math.Max(fromBar, toBar));
        bool hadRefrain = canto.Sections.Any(s => s.Kind == CantoSectionKind.Ritornello);
        bool hadInterlude = canto.Sections.Any(s => s.Kind == CantoSectionKind.Interludio);
        Cut(canto, bars, bars.TickAt(fromBar), bars.TickAt(toBar + 1));
        Place(canto, bars, bars.TickAt(fromBar), bars.TickAt(toBar + 1), kind);
        // A first refrain is sung at the start and after every stanza (4 Dec 2026, user: «prima c'è il ritornello, poi la
        // strofa 1, ritornello, strofa 2, ritornello, strofa 3» and the refrain again at the end); a first interlude goes
        // between the stanzas: the usual forms
        if (kind == CantoSectionKind.Ritornello && !hadRefrain) UsualRefrainOrder(canto);
        if (kind == CantoSectionKind.Interludio && !hadInterlude) SetInterludeBetweenStanzas(canto, true);
        Tidy(canto);
    }

    /// <summary>Bars <paramref name="fromBar"/>..<paramref name="toBar"/> belong to no section any more (they are not played).</summary>
    public static void Clear(Canto canto, BarMap bars, int fromBar, int toBar)
    {
        (fromBar, toBar) = (Math.Min(fromBar, toBar), Math.Max(fromBar, toBar));
        Cut(canto, bars, bars.TickAt(fromBar), bars.TickAt(toBar + 1));
        Tidy(canto);
    }

    /// <summary>
    /// Moves the start of <paramref name="section"/> by whole beats (negative = earlier: an upbeat). The section that
    /// ends where it starts follows, so no note is lost or played twice; it never passes a neighbour's start or its own end.
    /// </summary>
    public static bool ShiftStart(Canto canto, BarMap bars, CantoSection section, int beats)
    {
        var (from, to) = Span(section, bars);
        long at = from;
        for (int i = 0; i < Math.Abs(beats); i++)
            at = beats < 0 ? at - bars.BeatLength(Math.Max(0, at - 1)) : at + bars.BeatLength(at);
        var others = canto.Sections.Where(s => !ReferenceEquals(s, section)).ToList();
        var before = others.FirstOrDefault(s => Span(s, bars).To == from);
        if (at < 0 || at >= to) return false;
        if (beats < 0)
        {
            // Earlier: the section before keeps at least a beat; with a gap before, it must not run into another section
            if (before != null) { if (at <= Span(before, bars).From) return false; }
            else if (others.Any(s => Span(s, bars) is var (a, b) && b > at && a < from)) return false;
        }
        SetFrom(section, bars, at);
        if (before != null) SetTo(before, bars, at);
        Tidy(canto);
        return true;
    }

    /// <summary>
    /// The first word sung in a section, joined from its syllables ("Ma-" "don-" "na," -> "Madonna"), of the lowest verse
    /// written there; null when the section has no words (13 Nov 2026, user: a start on the 3rd beat must say «Ma-donna»
    /// so whoever sets the canto sees the section starts on the right note).
    /// </summary>
    public static string? FirstWord(MidiSong song, BarMap bars, CantoSection section)
    {
        var (from, to) = Span(section, bars);
        var inside = song.Events.Where(e => e.Kind == MidiSongEventKind.Lyric && !string.IsNullOrWhiteSpace(e.Text) && e.Tick >= from && e.Tick < to).ToList();
        if (inside.Count == 0) return null;
        int verse = inside.Min(e => e.Data1);
        var sb = new System.Text.StringBuilder();
        long last = -1;
        foreach (var e in inside.Where(e => e.Data1 == verse))
        {
            if (e.Tick == last) continue;
            last = e.Tick;
            string raw = e.Text!.Replace("_", " ");
            if (sb.Length > 0 && raw.StartsWith(' ')) break;   // " da" starts a new word
            string syllable = raw.Trim();
            if (syllable.Length == 0) continue;
            bool goesOn = syllable.EndsWith('-');
            sb.Append(syllable.TrimEnd('-'));
            if (!goesOn || sb.Length >= 24) break;
        }
        string word = sb.ToString().Trim().TrimEnd(',', '.', ';', ':', '!', '?', '»');
        return word.Length == 0 ? null : word;
    }

    // ------------------------------------------------------------------ order switches

    public static bool RefrainFirst(Canto c) => c.Before.Contains(BaseName(CantoSectionKind.Ritornello));
    public static bool RefrainAfterEachStanza(Canto c) => c.Round.Contains(BaseName(CantoSectionKind.Ritornello));
    public static bool InterludeBetweenStanzas(Canto c) => c.Round.Contains(BaseName(CantoSectionKind.Interludio));

    /// <summary>The usual form of a hymn with a refrain: Ritornello → Strofa 1 → Ritornello → … → Strofa n → Ritornello.</summary>
    public static void UsualRefrainOrder(Canto c)
    {
        SetRefrainFirst(c, true);
        SetRefrainAfterEachStanza(c, true);
    }

    public static void SetRefrainFirst(Canto c, bool on)
    {
        string rit = BaseName(CantoSectionKind.Ritornello);
        c.Before.RemoveAll(n => n == rit);
        if (on) c.Before.Insert(0, rit);
    }

    public static void SetRefrainAfterEachStanza(Canto c, bool on)
    {
        string rit = BaseName(CantoSectionKind.Ritornello);
        c.Round.RemoveAll(n => n == rit);
        if (!on) return;
        int stanza = c.Round.IndexOf(BaseName(CantoSectionKind.Strofa));
        c.Round.Insert(stanza < 0 ? c.Round.Count : stanza + 1, rit);
    }

    public static void SetInterludeBetweenStanzas(Canto c, bool on)
    {
        string interlude = BaseName(CantoSectionKind.Interludio);
        c.Round.RemoveAll(n => n == interlude);
        if (on) c.Round.Add(interlude);
    }

    /// <summary>The order in words: "Introduzione → Ritornello → Strofa → Ritornello → … → Coda".</summary>
    /// <param name="stanzas">The stanzas written with words, when known (13 Nov 2026, user: «scrive strofa 1 e strofa 2 ma le
    /// strofe sono 1»): one stanza is said once, more are counted to the last; null = the round repeated without a count.</param>
    public static string Describe(Canto c, int? stanzas = null)
    {
        var parts = new List<string>();
        if (c.Intro != null) parts.Add(L.Numbered(c.Intro));
        parts.AddRange(c.Before.Select(L.Numbered));
        if (c.Round.Count > 0)
        {
            parts.Add(Round(1));
            if (stanzas is not 1) parts.Add(Round(2));
            if (stanzas is null or > 3) parts.Add("…");
            if (stanzas > 2) parts.Add(Round(stanzas.Value));
        }
        parts.AddRange(c.After.Select(L.Numbered));
        return parts.Count == 0 ? L.T("nessuna sezione") : string.Join("  →  ", parts);

        string Round(int k) => string.Join(" + ", c.Round.Select(n => n == BaseName(CantoSectionKind.Strofa) ? L.F("Strofa {0}", k) : L.Numbered(n)));
    }

    // ------------------------------------------------------------------ internals

    /// <summary>The tick of the first event at or after a time (a verse start found in seconds).</summary>
    private static long TickNear(MidiSong song, double seconds)
    {
        foreach (var e in song.Events)
            if (e.Seconds >= seconds - 1e-3) return e.Tick;
        return song.Events.Count == 0 ? 0 : song.Events[^1].Tick;
    }

    /// <summary>Takes [from, to) out of every section: sections inside go, sections across are trimmed or split.</summary>
    private static void Cut(Canto canto, BarMap bars, long from, long to)
    {
        foreach (var s in canto.Sections.ToList())
        {
            var (a, b) = Span(s, bars);
            if (b <= from || a >= to) continue;
            if (a >= from && b <= to) { canto.Sections.Remove(s); continue; }
            if (a < from && b > to)
            {
                SetTo(s, bars, from);
                Place(canto, bars, to, b, s.Kind);
                continue;
            }
            if (a < from) SetTo(s, bars, from);
            else SetFrom(s, bars, to);
        }
    }

    private static void Place(Canto canto, BarMap bars, long from, long to, CantoSectionKind kind)
    {
        var s = new CantoSection { Kind = kind, Name = BaseName(kind) };
        SetFrom(s, bars, from);
        SetTo(s, bars, to);
        canto.Sections.Add(s);
    }

    private static void SetFrom(CantoSection s, BarMap bars, long tick)
    {
        var (bar, beat) = bars.At(tick);
        s.FromBar = bar;
        s.FromBeat = beat;
    }

    /// <summary>The end is exclusive: a bar line means "to the end of the bar before", otherwise "just before this beat".</summary>
    private static void SetTo(CantoSection s, BarMap bars, long tick)
    {
        if (tick >= bars.TickAt(bars.Count + 1)) { s.ToBar = bars.Count; s.ToBeat = 0; return; }
        var (bar, beat) = bars.At(tick);
        if (bars.TickAt(bar) == tick) { s.ToBar = bar - 1; s.ToBeat = 0; }
        else { s.ToBar = bar; s.ToBeat = beat; }
    }

    /// <summary>
    /// Sections in the order they are written, numbered when a kind has more than one; the introduction and the coda in
    /// their places; stanzas always in the round; names of kinds no longer marked dropped from the order.
    /// </summary>
    internal static void Tidy(Canto canto)
    {
        canto.Sections.Sort((x, y) => x.FromBar != y.FromBar ? x.FromBar.CompareTo(y.FromBar) : x.FromBeat.CompareTo(y.FromBeat));
        // One refrain, one introduction, one coda (6 Nov 2026, user: bars marked one at a time made «Ritornello 1, 2, 3, 4»;
        // "se sono attaccate è un solo ritornello"): touching sections of one kind become one. Stanzas stay apart: two
        // stanzas written one after the other are two stanzas.
        for (int i = canto.Sections.Count - 1; i > 0; i--)
        {
            var (a, b) = (canto.Sections[i - 1], canto.Sections[i]);
            if (a.Kind != b.Kind || a.Kind == CantoSectionKind.Strofa) continue;
            bool touching = a.ToBeat <= 0 ? b.FromBar == a.ToBar + 1 && b.FromBeat <= 1 : b.FromBar == a.ToBar && b.FromBeat == a.ToBeat;
            if (!touching) continue;
            a.ToBar = b.ToBar;
            a.ToBeat = b.ToBeat;
            canto.Sections.RemoveAt(i);
        }
        foreach (var group in canto.Sections.GroupBy(s => s.Kind))
        {
            var list = group.ToList();
            for (int i = 0; i < list.Count; i++) list[i].Name = list.Count == 1 ? BaseName(group.Key) : $"{BaseName(group.Key)} {i + 1}";
        }
        bool Has(CantoSectionKind k) => canto.Sections.Any(s => s.Kind == k);
        canto.Intro = Has(CantoSectionKind.Introduzione) ? BaseName(CantoSectionKind.Introduzione) : null;
        canto.After = Has(CantoSectionKind.Coda) ? [BaseName(CantoSectionKind.Coda)] : [];
        var marked = canto.Sections.Select(s => BaseName(s.Kind)).ToHashSet(StringComparer.OrdinalIgnoreCase);   // names are found whatever their capitals, as Canto.Section
        canto.Before.RemoveAll(n => !marked.Contains(n));
        canto.Round.RemoveAll(n => !marked.Contains(n));
        string stanza = BaseName(CantoSectionKind.Strofa);
        if (Has(CantoSectionKind.Strofa) && !canto.Round.Contains(stanza, StringComparer.OrdinalIgnoreCase)) canto.Round.Insert(0, stanza);
    }

    /// <summary>
    /// The bar the attack «prime battute» starts from: the first bar of the first section sung (as CantoRender plays it);
    /// 0 when the canto has none.
    /// </summary>
    public static int AttackFromBar(Canto canto) =>
        canto.Before.Concat(canto.Round).Select(n => canto.SectionFor(n, 1)).FirstOrDefault(s => s != null)?.FromBar ?? 0;

    /// <summary>
    /// After <paramref name="count"/> bars were written before the first one (MusicXmlEdit.PrependBars, 11 Nov 2026): every
    /// section moves on by them and the new bars become the introduction the organ plays before the choir.
    /// </summary>
    public static CantoSection InsertIntro(Canto canto, int count)
    {
        foreach (var s in canto.Sections)
        {
            s.FromBar += count;
            s.ToBar += count;
        }
        string name = BaseName(CantoSectionKind.Introduzione);
        for (int n = 2; canto.Section(name) != null; n++) name = $"{BaseName(CantoSectionKind.Introduzione)} {n}";
        var intro = new CantoSection { Name = name, Kind = CantoSectionKind.Introduzione, FromBar = 1, ToBar = count };
        canto.Sections.Insert(0, intro);
        canto.Intro = name;
        canto.Attack = CantoAttack.Introduzione;
        return intro;
    }

    /// <summary>
    /// The introduction written at the start of the score (bars 1..n, as <see cref="InsertIntro"/> leaves it), or null
    /// when the canto's introduction is somewhere else or there is none.
    /// </summary>
    public static CantoSection? WrittenIntro(Canto canto) =>
        canto.Intro != null && canto.Section(canto.Intro) is { Kind: CantoSectionKind.Introduzione, FromBar: 1 } intro ? intro : null;

    /// <summary>
    /// After the bars of the written introduction were taken out of the score (MusicXmlEdit.RemoveFirstBars): its section
    /// goes, every other one moves back, the canto starts with no attack.
    /// </summary>
    public static void RemoveIntro(Canto canto, CantoSection intro)
    {
        int count = intro.ToBar - intro.FromBar + 1;
        canto.Sections.Remove(intro);
        foreach (var s in canto.Sections)
        {
            s.FromBar = Math.Max(1, s.FromBar - count);
            s.ToBar = Math.Max(1, s.ToBar - count);
        }
        canto.Before.RemoveAll(n => n == intro.Name);
        canto.Intro = null;
        canto.Attack = CantoAttack.Nessuno;
    }
    /// <summary>
    /// The written introduction made longer or shorter by <paramref name="bars"/> bars (25 Nov 2026: bars of the
    /// introduction added and taken away at will): its last bar moves, every other section with it. The score must have
    /// been changed by the same number of bars inside the introduction.
    /// </summary>
    public static void ResizeIntro(Canto canto, CantoSection intro, int bars)
    {
        foreach (var s in canto.Sections)
            if (!ReferenceEquals(s, intro))
            {
                s.FromBar = Math.Max(1, s.FromBar + bars);
                s.ToBar = Math.Max(1, s.ToBar + bars);
            }
        intro.ToBar += bars;
    }
}
