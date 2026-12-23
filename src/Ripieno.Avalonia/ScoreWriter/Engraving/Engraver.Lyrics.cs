using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace Ripieno.ScoreWriter.Engraving;

/// <summary>Testo cantato: sillabe centrate sotto le note, strofe una sotto l'altra, trattini fra le sillabe.</summary>
public sealed partial class Engraver
{
    sealed record LyricItem(int Page, SysLayout Sys, int Staff, int Voice, int Verse, int Measure, int Tick,
        double Left, double Right, double MidY, bool Hyphen);

    /// <summary>Every note and rest of a voice, in order, with where its head ends: the extender line of a held syllable runs to it.</summary>
    sealed record LyricNote(int Page, SysLayout Sys, int Staff, int Voice, int Measure, int Tick, double HeadRight, bool Rest,
        IReadOnlyList<string> Lyrics);

    readonly List<LyricItem> lyricItems = new();
    readonly List<LyricNote> lyricNotes = new();

    double LyricLine => 1.9 * sp;
    const double LyricSize = 12;

    void DrawLyrics(DrawingContext dc, EvInfo info)
    {
        var e = info.Ev;
        double top = info.StaffTop + info.Sys.LyricOffset[info.Ref.Staff];
        double cx = info.X + info.HeadW / 2;
        if (!(e.IsRest && e.Invisible))
            lyricNotes.Add(new LyricNote(info.Sys.Page, info.Sys, info.Ref.Staff, info.Ref.Voice, info.Ref.Measure, info.Ref.Tick,
                info.X + info.HeadW, e.IsRest, e.Lyrics));
        if (e.IsRest) return;
        res.LyricPlaces.Add(new LyricPlace(info.Sys.Page, info.Ref, cx, top, LyricLine));
        if (e.Lyrics.Count == 0) return;
        var brush = IsSelected(info.Ref) ? SelBrush : Ink;
        for (int v = 0; v < e.Lyrics.Count; v++)
        {
            string syl = e.Lyrics[v];
            if (string.IsNullOrWhiteSpace(syl)) continue;
            bool hyphen = syl.EndsWith('-');
            string shown = hyphen ? syl[..^1] : syl;
            var g = Glyphs.Text(shown, Glyphs.TextFont, LyricSize);
            double y = top + v * LyricLine;
            // la sillaba e' centrata sulla testa della nota, ma la parola non deve uscire dal margine sinistro
            double w = g.Bounds.Width, left = Math.Max(info.Sys.X0, cx - w / 2);
            // origine della riga di testo: tutte le sillabe sulla stessa linea di base
            if (o.TypedLyric != (info.Ref, v))
            using (dc.PushTransform(Matrix.CreateTranslation(left - g.Bounds.Left, y))) {
            dc.DrawGeometry(brush, null, g);
            }
            double midY = y + LyricSize * 0.62;
            lyricItems.Add(new LyricItem(info.Sys.Page, info.Sys, info.Ref.Staff, info.Ref.Voice, v,
                info.Ref.Measure, info.Ref.Tick, left, left + w, midY, hyphen));
        }
    }

    /// <summary>Trattini fra sillabe della stessa parola, anche a cavallo di due sistemi.</summary>
    void DrawHyphens()
    {
        var pen = new Pen(Ink, 0.12 * sp);
        var stanzas = lyricItems.GroupBy(i => (i.Staff, i.Voice)).ToDictionary(g => g.Key, g => g.Max(i => i.Verse) + 1);
        foreach (var grp in lyricItems.GroupBy(i => (i.Staff, i.Voice, i.Verse)))
        {
            var items = grp.OrderBy(i => i.Measure).ThenBy(i => i.Tick).ToList();
            // the number of the stanza before its first syllable, as hymnals print it, when there is more than one; where
            // stanzas start together (a refrain sung first by stanza 1 alone, 4 Dec 2026: «sulla seconda strofa c'è 2 ma
            // sulla prima non c'è 1») every stanza is numbered there, not at the refrain
            var line = lyricItems.Where(i => i.Staff == grp.Key.Staff && i.Voice == grp.Key.Voice).ToList();
            var shared = line.GroupBy(i => i.Verse).Select(v => v.OrderBy(i => i.Measure).ThenBy(i => i.Tick).First())
                .Select(i => (i.Measure, i.Tick)).Where(p => line.Where(i => (i.Measure, i.Tick) == p).Select(i => i.Verse).Distinct().Count() > 1)
                .ToHashSet();
            var numbered = items.Where(i => shared.Contains((i.Measure, i.Tick))).ToList();
            if (numbered.Count == 0 && items.Count > 0) numbered.Add(items[0]);
            if (stanzas[(grp.Key.Staff, grp.Key.Voice)] > 1)
            foreach (var first in numbered)
            {
                var g = Glyphs.Text($"{first.Verse + 1}.", Glyphs.TextFont, LyricSize);
                using var ndc = res.Pages[first.Page].Append();
                double nx = first.Left - g.Bounds.Width - 0.5 * sp;
                using (ndc.PushTransform(Matrix.CreateTranslation(nx - g.Bounds.Left, first.MidY - LyricSize * 0.62)))
                    ndc.DrawGeometry(Ink, null, g);
            }
            for (int k = 0; k < items.Count; k++)
            {
                var a = items[k];
                if (!a.Hyphen) continue;
                var b = k + 1 < items.Count ? items[k + 1] : null;
                using var dc = res.Pages[a.Page].Append();
                if (b != null && b.Sys == a.Sys)
                {
                    double gap = b.Left - a.Right;
                    if (gap < 0.25 * sp) continue;   // syllables touching: no room at all
                    double c = (a.Right + b.Left) / 2, half = Math.Min(0.5 * sp, gap / 3);
                    dc.DrawLine(pen, new Point(c - half, a.MidY), new Point(c + half, a.MidY));
                }
                else
                {
                    // la parola continua nel sistema seguente: trattino dopo la sillaba
                    dc.DrawLine(pen, new Point(a.Right + 0.4 * sp, a.MidY), new Point(a.Right + 1.2 * sp, a.MidY));
                }
            }
        }
        DrawExtenders();
    }

    /// <summary>
    /// The line under a word's last syllable held over more notes (melisma, «_» when typing), as hymnals and MuseScore draw
    /// it: from the syllable to the end of the last note it is held on, also on the next system. Not drawn after the last
    /// syllable of a stanza that simply stops (no syllable after it), nor across a rest.
    /// </summary>
    void DrawExtenders()
    {
        var pen = new Pen(Ink, 0.1 * sp);
        var notes = lyricNotes.GroupBy(n => (n.Staff, n.Voice)).ToDictionary(g => g.Key, g => g.OrderBy(n => n.Measure).ThenBy(n => n.Tick).ToList());
        foreach (var a in lyricItems.Where(i => !i.Hyphen))
        {
            if (!notes.TryGetValue((a.Staff, a.Voice), out var line)) continue;
            int k = line.FindIndex(n => n.Measure == a.Measure && n.Tick == a.Tick);
            if (k < 0) continue;
            int last = k;
            while (last + 1 < line.Count && !line[last + 1].Rest && Syl(line[last + 1], a.Verse).Length == 0) last++;
            if (last == k) continue;
            bool goesOn = line.Skip(last + 1).Any(n => Syl(n, a.Verse).Length > 0);
            if (!goesOn) continue;
            // one stroke per system: from the syllable (or the system's start) to the last held note on that system
            foreach (var part in line.Skip(k).Take(last - k + 1).GroupBy(n => n.Sys))
            {
                var sys = part.Key;
                double x0 = sys == a.Sys ? a.Right + 0.2 * sp : sys.ContentX;
                double x1 = part.Max(n => n.HeadRight);
                if (x1 - x0 < 0.6 * sp) continue;
                double y = MidYOn(sys, a) + LyricSize * 0.38;   // on the baseline of the words
                using var dc = res.Pages[sys.Page].Append();
                dc.DrawLine(pen, new Point(x0, y), new Point(x1, y));
            }
        }
    }

    static string Syl(LyricNote n, int verse) => verse < n.Lyrics.Count ? n.Lyrics[verse] : "";

    /// <summary>The middle of the syllable's line on another system (same staff and stanza), for an extender carried over.</summary>
    double MidYOn(SysLayout sys, LyricItem a) =>
        sys == a.Sys ? a.MidY : sys.Y + sys.Offsets[a.Staff] + sys.LyricOffset[a.Staff] + a.Verse * LyricLine + LyricSize * 0.62;
}
