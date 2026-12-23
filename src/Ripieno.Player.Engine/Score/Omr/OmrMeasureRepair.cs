using System.Globalization;
using System.Xml.Linq;

namespace Ripieno.Player.Engine.Score.Omr;

/// <summary>
/// Repairs the two slips optical recognition makes most in hymn books, where two voices share a staff (9 Nov 2026,
/// «Magnificat»: «Re. ’ Re» over «Fa♯. Fa♯» came out as a half without its dot and the second «Re» parked in a
/// voice of its own, so the bar had 3 beats instead of 4):
/// <list type="bullet">
/// <item>a dot lost: a voice is short by half of one of its notes, and the other voice of the staff has, at the same
/// moment, that note dotted (the two voices of a hymn move together);</item>
/// <item>a parked note: a voice the part hardly uses holds notes that last exactly what another voice of the staff is
/// short of; they go at the end of that voice.</item>
/// </list>
/// Only bars that do not add up are touched; the pickup and the last bar are left alone. Every repair is told in words.
/// A page without a time signature (10 Nov 2026, «Nunc dimittis»: a psalm tune in free bars of 14 and 16
/// quarters) has bars as long as their longest voice: the same repairs run against that length, and each bar gets its
/// length written as a time signature that is not printed, so what reads the file afterwards does not cut it in 4/4.
/// When every bar is a whole number of 4/4 bars nothing changes: that is a page in common time whose signature (and
/// often some barlines) the recognition lost, and cutting it in 4/4 falls on the printed barlines.
/// </summary>
internal static partial class OmrMeasureRepair
{
    private sealed class Segment
    {
        public int Start;
        public readonly List<XElement> Items = [];
        public string? Voice => Items.FirstOrDefault(i => i.Name.LocalName == "note") is { } n ? n.Element("voice")?.Value ?? "1" : null;
        public int End => Start + Items.Sum(Length);
    }

    public static List<string> Repair(XElement root, IReadOnlyList<string> partNames)
    {
        var repairs = LateColumns(root, partNames);
        repairs.AddRange(MisreadTime(root));
        var free = root.Descendants("time").Any() ? null : FreeBars(root);
        if (free != null && free.All(length => Math.Abs(length / 4 - Math.Round(length / 4)) < 1e-6)) free = null;
        int partIndex = 0;
        foreach (var part in root.Elements("part"))
        {
            string partName = partIndex < partNames.Count ? partNames[partIndex] : L.F("parte {0}", partIndex + 1);
            partIndex++;
            var measures = part.Elements("measure").ToList();
            // How many bars each voice appears in: a voice of one or two bars is where notes get parked
            var uses = measures.SelectMany(m => m.Elements("note").Select(n => n.Element("voice")?.Value ?? "1").Distinct())
                .GroupBy(v => v).ToDictionary(g => g.Key, g => g.Count());
            int divisions = 1, beats = 0, beatType = 4;
            for (int m = 0; m < measures.Count; m++)
            {
                var measure = measures[m];
                if (measure.Element("attributes") is { } attr)
                {
                    if (Int(attr.Element("divisions")) is > 0 and var d) divisions = d;
                    if (attr.Element("time") is { } time && Int(time.Element("beats")) is > 0 and var b && Int(time.Element("beat-type")) is > 0 and var bt) { beats = b; beatType = bt; }
                }
                int expected;
                if (free != null)
                {
                    // No time signature on the page: the bar is as long as its longest voice, in whatever part
                    double length = m < free.Count ? free[m] * divisions : 0;
                    if (length <= 0 || Math.Abs(length - Math.Round(length)) > 1e-6) continue;
                    expected = (int)Math.Round(length);
                }
                else
                {
                    if (beats == 0 || m == 0 || m == measures.Count - 1) continue;
                    if (beats * 4 * divisions % beatType != 0) continue;
                    expected = beats * 4 * divisions / beatType;
                }
                var segments = Segments(measure);
                var fixes = LostDots(segments, expected).ToList();
                fixes.AddRange(ParkedNotes(segments, expected, uses, measures.Count, continuationOnly: free != null));
                if (fixes.Count == 0) continue;
                repairs.AddRange(fixes.Select(f => L.F("Battuta {0}, {1}: {2}", m + 1, partName, f)));
                Rebuild(measure, segments);
            }
        }
        if (free != null) WriteFreeBars(root, free);
        return repairs;
    }

    // ------------------------------------------------------------------ a time signature read wrong

    /// <summary>
    /// The time signature misread (14 Nov 2026, Sequeri's «Ave Maria»: a printed 2/4 read as 3/4 by Audiveris, so every bar
    /// was «2 tempi invece di 3»): when the page has one time signature and at least seven bars in ten between the first
    /// and the last are all as long as one another, but not as long as the signature says, the bars are right and the
    /// signature wrong. It is written again with the bars' length (same beat unit). A page whose bars disagree among
    /// themselves is left alone: those are notes lost or doubled, for the repairs below.
    /// </summary>
    private static IEnumerable<string> MisreadTime(XElement root)
    {
        var times = root.Descendants("time").ToList();
        if (times.Count == 0) yield break;
        var signatures = times.Select(t => (Beats: Int(t.Element("beats")), Type: Int(t.Element("beat-type")))).Distinct().ToList();
        if (signatures.Count != 1 || signatures[0].Beats <= 0 || signatures[0].Type <= 0) yield break;
        var (beats, type) = signatures[0];
        var lengths = FreeBars(root);
        if (lengths.Count < 6) yield break;
        var middle = lengths.Skip(1).Take(lengths.Count - 2).Where(l => l > 0).ToList();
        if (middle.Count < 4) yield break;
        var common = middle.GroupBy(l => Math.Round(l * 8) / 8).OrderByDescending(g => g.Count()).First();
        double written = beats * 4.0 / type, found = common.Key;
        if (common.Count() < 0.7 * middle.Count || Math.Abs(found - written) < 1e-6) yield break;
        double newBeats = found * type / 4;
        if (newBeats < 1 || Math.Abs(newBeats - Math.Round(newBeats)) > 1e-6) yield break;
        foreach (var time in times)
            time.Element("beats")!.Value = ((int)Math.Round(newBeats)).ToString(CultureInfo.InvariantCulture);
        yield return L.F("Tempo letto {0}/{1}, ma {2} battute su {3} sono di {4}/{1}: corretto in {4}/{1}.",
            beats, type, common.Count(), middle.Count, (int)Math.Round(newBeats));
    }

    // ------------------------------------------------------------------ bars without a time signature

    /// <summary>The length of every bar in quarters: its longest voice, in whatever part (the parts share the barlines).</summary>
    private static List<double> FreeBars(XElement root)
    {
        var lengths = new List<double>();
        foreach (var part in root.Elements("part"))
        {
            int divisions = 1, m = 0;
            foreach (var measure in part.Elements("measure"))
            {
                if (Int(measure.Element("attributes")?.Element("divisions")) is > 0 and var d) divisions = d;
                double end = Segments(measure).Where(s => s.Voice != null).Select(s => s.End).DefaultIfEmpty(0).Max() / (double)divisions;
                if (m == lengths.Count) lengths.Add(end);
                else lengths[m] = Math.Max(lengths[m], end);
                m++;
            }
        }
        return lengths;
    }

    /// <summary>Every bar whose length differs from the one before says it, as a time signature that is not printed.</summary>
    private static void WriteFreeBars(XElement root, List<double> lengths)
    {
        foreach (var part in root.Elements("part"))
        {
            double before = 0;
            int m = 0;
            foreach (var measure in part.Elements("measure"))
            {
                double length = m < lengths.Count ? lengths[m] : 0;
                m++;
                if (length <= 0 || Math.Abs(length - before) < 1e-6) continue;
                before = length;
                // In quarters when it is a whole number of them, else in the smallest note that divides it
                int unit = 4;
                while (unit < 64 && Math.Abs(length * unit / 4 - Math.Round(length * unit / 4)) > 1e-6) unit *= 2;
                var time = new XElement("time", new XAttribute("print-object", "no"),
                    new XElement("beats", ((int)Math.Round(length * unit / 4)).ToString(CultureInfo.InvariantCulture)),
                    new XElement("beat-type", unit.ToString(CultureInfo.InvariantCulture)));
                var attributes = measure.Element("attributes");
                if (attributes == null)
                {
                    attributes = new XElement("attributes");
                    if (measure.Element("print") is { } print) print.AddAfterSelf(attributes);
                    else measure.AddFirst(attributes);
                }
                if (attributes.Element("key") is { } key) key.AddAfterSelf(time);
                else if (attributes.Element("divisions") is { } divisions) divisions.AddAfterSelf(time);
                else attributes.AddFirst(time);
            }
        }
    }

    // ------------------------------------------------------------------ the two repairs

    private static IEnumerable<string> LostDots(List<Segment> segments, int expected)
    {
        foreach (string voice in segments.Select(s => s.Voice).OfType<string>().Distinct().ToList())
        {
            int missing = expected - segments.Where(s => s.Voice == voice).Max(s => s.End);
            if (missing <= 0) continue;
            foreach (var (note, onset, seg) in Heads(segments, voice).ToList())
            {
                if (Duration(note) != 2 * missing || note.Element("dot") != null) continue;
                string staff = note.Element("staff")?.Value ?? "1";
                bool otherDotted = Heads(segments, null).Any(h => (h.Note.Element("voice")?.Value ?? "1") != voice
                    && (h.Note.Element("staff")?.Value ?? "1") == staff && h.Onset == onset && Duration(h.Note) == 3 * missing && h.Note.Element("dot") != null);
                if (!otherDotted) continue;
                foreach (var n in ChordOf(seg, note).ToList()) AddDot(n, missing);
                yield return L.F("aggiunto il punto a una nota della voce {0} (l'altra voce, insieme a lei, è puntata).", voice);
                break;
            }
        }
    }

    /// <param name="continuationOnly">The bar's length is itself worked out from the voices (no time signature): a voice is only
    /// taken for a parked one when it begins exactly where the short voice stops.</param>
    private static IEnumerable<string> ParkedNotes(List<Segment> segments, int expected, Dictionary<string, int> uses, int bars, bool continuationOnly = false)
    {
        foreach (string parked in segments.Select(s => s.Voice).OfType<string>().Distinct().ToList())
        {
            bool used = uses.GetValueOrDefault(parked) * 4 > bars;   // a voice the part really uses
            var mine = segments.Where(s => s.Voice == parked).ToList();
            var notes = mine.SelectMany(s => s.Items).Where(i => i.Name.LocalName == "note").ToList();
            int length = notes.Where(n => n.Element("chord") == null && n.Element("grace") == null).Sum(Duration);
            if (length <= 0) continue;
            string staff = notes[0].Element("staff")?.Value ?? "1";
            var shortVoices = segments.Where(s => s.Voice is { } v && v != parked && s.Items.Any(i => i.Name.LocalName == "note" && (i.Element("staff")?.Value ?? "1") == staff))
                .GroupBy(s => s.Voice!).Where(g => expected - g.Max(s => s.End) == length).ToList();
            if (shortVoices.Count != 1) continue;
            // A voice the part uses often is still a parked one here when it begins exactly where the short voice stops
            // and fills it to the end of the bar: it is that voice going on (a short score has no rarely used voice)
            if ((used || continuationOnly) && Heads(segments, parked).Select(h => h.Onset).DefaultIfEmpty(-1).Min() != shortVoices[0].Max(s => s.End)) continue;
            string voice = shortVoices[0].Key;
            var target = shortVoices[0].MaxBy(s => s.End)!;
            foreach (var s in mine) s.Items.RemoveAll(i => i.Name.LocalName is "note" or "forward");
            foreach (var n in notes)
            {
                if (n.Element("voice") is { } v) v.Value = voice;
                else n.Element("duration")?.AddAfterSelf(new XElement("voice", voice));
            }
            target.Items.AddRange(notes);
            yield return L.F("la nota messa a parte (voce {0}) va alla fine della voce {1}, che senza era corta.", parked, voice);
        }
    }

    // ------------------------------------------------------------------ the measure as voices

    /// <summary>The measure cut at every backup: each piece runs forward in time from where it starts.</summary>
    private static List<Segment> Segments(XElement measure)
    {
        var segments = new List<Segment> { new() };
        int cursor = 0;
        foreach (var el in measure.Elements())
        {
            if (el.Name.LocalName == "backup")
            {
                cursor -= Duration(el);
                segments.Add(new Segment { Start = cursor });
                continue;
            }
            segments[^1].Items.Add(el);
            cursor += Length(el);
        }
        return segments;
    }

    /// <summary>The measure written again from its pieces, with the backups and forwards that join them worked out anew.</summary>
    private static void Rebuild(XElement measure, List<Segment> segments)
    {
        measure.RemoveNodes();
        int end = 0;
        foreach (var seg in segments)
        {
            if (seg.Items.Count == 0) continue;
            int gap = seg.Start - end;
            if (gap < 0) measure.Add(new XElement("backup", new XElement("duration", -gap)));
            else if (gap > 0) measure.Add(new XElement("forward", new XElement("duration", gap)));
            measure.Add(seg.Items);
            end = seg.End;
        }
    }

    /// <summary>The notes that start a chord (or stand alone) in a voice (null = every voice), with when they start.</summary>
    private static IEnumerable<(XElement Note, int Onset, Segment Segment)> Heads(List<Segment> segments, string? voice)
    {
        foreach (var seg in segments)
        {
            if (voice != null && seg.Voice != voice) continue;
            int cursor = seg.Start;
            foreach (var el in seg.Items)
            {
                if (el.Name.LocalName == "note" && el.Element("chord") == null && el.Element("grace") == null) yield return (el, cursor, seg);
                cursor += Length(el);
            }
        }
    }

    private static IEnumerable<XElement> ChordOf(Segment seg, XElement head)
    {
        yield return head;
        for (int i = seg.Items.IndexOf(head) + 1; i < seg.Items.Count && seg.Items[i].Name.LocalName == "note" && seg.Items[i].Element("chord") != null; i++)
            yield return seg.Items[i];
    }

    private static void AddDot(XElement note, int more)
    {
        note.Element("duration")!.Value = (Duration(note) + more).ToString(CultureInfo.InvariantCulture);
        var dot = new XElement("dot");
        if (note.Element("type") is { } type) type.AddAfterSelf(dot);
        else note.Element("duration")!.AddAfterSelf(dot);
    }

    /// <summary>How far an element moves the time of its voice: a note (not in a chord, not grace) or a forward.</summary>
    private static int Length(XElement el) => el.Name.LocalName switch
    {
        "note" when el.Element("chord") == null && el.Element("grace") == null => Duration(el),
        "forward" => Duration(el),
        _ => 0,
    };

    private static int Duration(XElement el) => Int(el.Element("duration"));

    private static int Int(XElement? el) =>
        el != null && int.TryParse(el.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0;
}
