namespace Ripieno.Player.Engine.Score.Pdf;

public static partial class PdfScoreReader
{
    private static readonly int[] SharpOrder = [3, 0, 4, 1, 5, 2, 6];   // F C G D A E B
    private static readonly int[] FlatOrder = [6, 2, 5, 1, 4, 0, 3];    // B E A D G C F

    private static int KeyAlter(int fifths, int step)
    {
        int letter = ((step % 7) + 7) % 7;
        if (fifths > 0) return SharpOrder.Take(fifths).Contains(letter) ? 1 : 0;
        if (fifths < 0) return FlatOrder.Take(-fifths).Contains(letter) ? -1 : 0;
        return 0;
    }

    private static string TypeName(int baseTicks) => baseTicks switch
    {
        >= 8 * Quarter => "breve",
        >= 4 * Quarter => "whole",
        >= 2 * Quarter => "half",
        >= Quarter => "quarter",
        >= Quarter / 2 => "eighth",
        >= Quarter / 4 => "16th",
        >= Quarter / 8 => "32nd",
        _ => "64th",
    };

    /// <summary>The systems one after the other: measures numbered, parts matched, times, voices and pitches worked out.</summary>
    private static void Assemble(List<PdfSystem> systems, PdfScore score)
    {
        // The parts are the first system's instruments
        var first = systems[0];


        var meterNow = (Beats: 4, BeatType: 4);
        var fifthsNow = new Dictionary<(int Part, int Staff), int>();
        var pendingTies = new List<(Head From, PdfPart Part, int Staff)>();
        int measure = 0;
        foreach (var sys in systems)
        {
            sys.FirstMeasure = measure;
            int count = sys.Bars.Count;
            var map = MapStaves(sys, first, score);

            // Time and key signatures that start a measure (a courtesy one at the end of the line counts in the next line)
            var top = sys.Staves[0];
            foreach (var (x, beats, type) in top.Times.Where(t => t.X < sys.Bars[^1] - 2))
            {
                int m = measure + Math.Max(0, sys.MeasureAt(x));
                score.Meters[m] = (beats, type);
            }
            foreach (var st in sys.Staves)
                if (map.TryGetValue(st, out var where))
                    foreach (var (x, fifths) in st.Keys.Where(k => k.X < sys.Bars[^1] - 2))
                    {
                        if (where.Part == 0 && where.Staff == 1) score.Keys[measure + Math.Max(0, sys.MeasureAt(x))] = fifths;
                    }

            for (int local = 0; local < count; local++)
            {
                int global = measure + local;
                if (score.Meters.TryGetValue(global, out var mt)) meterNow = mt;
                int meterTicks = meterNow.Beats * 4 * Quarter / meterNow.BeatType;
                var events = sys.Events.Where(e => e.Measure == local).ToList();
                int length = Timing(events, meterTicks);
                score.MeasureLengths.Add(length);
                if (length > meterTicks + 1 && !events.Any(e => e.WholeRest) && score.Meters.Count > 0)
                    score.Warnings.Add(L.F("Battuta {0}: dura {1:0.##} quarti, più del tempo in chiave: controlla a orecchio (una terzina non letta?).", global + 1, length * 4.0 / Quarter / 4));
                foreach (var st in sys.Staves)
                {
                    if (!map.TryGetValue(st, out var where)) continue;
                    var mine = events.Where(e => ReferenceEquals(e.Staff, st)).ToList();
                    Voices(mine, st);
                    Pitches(mine, st, fifthsNow, where);
                    foreach (var ev in mine.OrderBy(e => e.Onset).ThenBy(e => e.Voice))
                        AddNotes(score.Parts[where.Part], ev, global, where.Staff, length);
                }
            }

            // Ties from the end of the previous line to this one
            foreach (var (from, part, staff) in pendingTies)
            {
                var st = map.FirstOrDefault(kv => ReferenceEquals(score.Parts[kv.Value.Part], part) && kv.Value.Staff == staff).Key;
                var to = st == null ? null : sys.Events.Where(e => ReferenceEquals(e.Staff, st) && e.Measure == 0 && !e.Rest)
                    .SelectMany(e => e.Heads).Where(h => h.Step == from.Step).OrderBy(h => h.Owner.Onset).FirstOrDefault();
                if (to?.Note is { } n) { n.TieStop = true; if (to.Written == null && from.Note != null) { n.Alter = from.Note.Alter; } }
                else if (from.Note != null) from.Note.TieStart = false;
            }
            pendingTies.Clear();
            foreach (var ev in sys.Events)
                foreach (var h in ev.Heads.Where(h => h.TieToNextSystem))
                    if (map.TryGetValue(ev.Staff, out var where)) pendingTies.Add((h, score.Parts[where.Part], where.Staff));
            measure += count;
        }
        if (!score.Meters.ContainsKey(0)) score.Meters[0] = (4, 4);
        if (!score.Keys.ContainsKey(0)) score.Keys[0] = 0;
    }

    /// <summary>
    /// Which part and staff each staff of a system is. Instruments are recognised by the name written before them («Org.»
    /// for «Organo», «S.» for «Solo»), else by their order. An instrument may show more staves later on (an organ's pedal
    /// staff hidden while empty): it grows, the staves counted from the top.
    /// </summary>
    private static Dictionary<StaffGeom, (int Part, int Staff)> MapStaves(PdfSystem sys, PdfSystem first, PdfScore score)
    {
        // First the instruments already known; one that appears only now (a voice silent during the introduction) is added
        // above the known instrument that follows it
        var matched = new PdfPart?[sys.Parts.Count];
        var taken = new HashSet<PdfPart>();
        // By the name written before the staves
        for (int g = 0; g < sys.Parts.Count; g++)
        {
            string label = Label(sys.Parts[g]);
            if (label.Length == 0) continue;
            var found = score.Parts.FirstOrDefault(p => !taken.Contains(p)
                && (p.Name.StartsWith(label, StringComparison.OrdinalIgnoreCase) || label.StartsWith(p.Name, StringComparison.OrdinalIgnoreCase)));
            if (found == null) continue;
            matched[g] = found;
            taken.Add(found);
        }
        // Without a name: the instrument in the same place among the known ones, with as many staves (or fewer shown)
        for (int g = 0; g < sys.Parts.Count; g++)
        {
            if (matched[g] != null) continue;
            int after = matched.Take(g).Where(p => p != null).Select(p => score.Parts.IndexOf(p!)).DefaultIfEmpty(-1).Max();
            int before = matched.Skip(g + 1).Where(p => p != null).Select(p => score.Parts.IndexOf(p!)).DefaultIfEmpty(score.Parts.Count).Min();
            var found = score.Parts.Where((p, i) => i > after && i < before && !taken.Contains(p) && (p.Staves == sys.Parts[g].Count || sys.Parts.Count == score.Parts.Count)).FirstOrDefault();
            if (found == null) continue;
            matched[g] = found;
            taken.Add(found);
        }
        for (int g = 0; g < sys.Parts.Count; g++)
        {
            if (matched[g] != null) continue;
            var group = sys.Parts[g];
            var part = new PdfPart { Name = Label(group) is { Length: > 0 } l ? l : $"Parte {score.Parts.Count + 1}" };
            var below = matched.Skip(g + 1).FirstOrDefault(p => p != null);
            score.Parts.Insert(below == null ? score.Parts.Count : score.Parts.IndexOf(below), part);
            matched[g] = part;
        }
        var map = new Dictionary<StaffGeom, (int, int)>();
        for (int g = 0; g < sys.Parts.Count; g++)
        {
            var group = sys.Parts[g];
            var part = matched[g]!;
            for (int s = part.Clefs.Count; s < group.Count; s++) part.Clefs.Add(group[s].Clefs.Count > 0 ? group[s].Clefs[0].Name : "F");
            part.Staves = Math.Max(part.Staves, group.Count);
            for (int s = 0; s < group.Count; s++) map[group[s]] = (score.Parts.IndexOf(part), s + 1);
        }
        return map;

        static string Label(List<StaffGeom> group)
        {
            string l = (group.Select(s => s.Label).FirstOrDefault(x => x.Length > 0 && !x.All(char.IsDigit)) ?? "").Trim().TrimEnd('.').Trim();
            return l;
        }
    }
    /// <summary>
    /// When each event of a measure starts. MuseScore puts what sounds together at the same x in every staff, so the
    /// events stand in columns; a column starts when the earliest note still sounding before it ends. Returns the
    /// measure's length: as played (a pickup is shorter), the time signature's for a measure of rests.
    /// </summary>
    internal static int Timing(List<Ev> events, int meterTicks)
    {
        var timed = events.Where(e => !e.WholeRest).ToList();
        foreach (var e in events.Where(e => e.WholeRest)) e.Onset = 0;
        if (timed.Count == 0) return meterTicks;
        double tol = timed[0].Staff.Space * 0.5;
        // Two voices a second apart on one staff: MuseScore moves one of them a head to the right, but they sound together
        var column = timed.ToDictionary(e => e, e => e.X);
        foreach (var e in timed.Where(e => e.HasStem || !e.Rest))
            foreach (var o in timed.Where(o => !ReferenceEquals(o, e) && ReferenceEquals(o.Staff, e.Staff) && !o.Rest && (o.StemUp != e.StemUp || !o.HasStem || !e.HasStem)))
            {
                double w = Math.Max(e.Heads.Max(h => h.G.W), o.Heads.Max(h => h.G.W));
                double dx = e.X - o.X;
                bool touching = e.Heads.Any(h => o.Heads.Any(k => Math.Abs(h.G.Y - k.G.Y) <= e.Staff.Space * 0.6));
                if (dx > tol && dx < w * 1.25 && touching) column[e] = Math.Min(column[e], o.X);
            }
        timed = timed.OrderBy(e => column[e]).ToList();
        var columns = new List<List<Ev>>();
        foreach (var e in timed)
            if (columns.Count > 0 && column[e] - column[columns[^1][0]] < tol) columns[^1].Add(e); else columns.Add([e]);
        int at = 0;
        var started = new List<Ev>();
        foreach (var col in columns)
        {
            if (started.Count > 0)
            {
                var ends = started.Select(e => e.Onset + e.Duration).Where(t => t > at).ToList();
                at = ends.Count > 0 ? ends.Min() : started.Max(e => e.Onset + e.Duration);
            }
            foreach (var e in col) { e.Onset = at; started.Add(e); }
        }
        // A whole-measure rest lasts what the measure lasts: the notes of the other staves say how long (a pickup is short)
        return started.Max(e => e.Onset + e.Duration);
    }

    /// <summary>Two voices on a staff when stems up and stems down sound together: up is the first, down the second.</summary>
    private static void Voices(List<Ev> events, StaffGeom st)
    {
        bool Overlap(Ev a, Ev b) => a.Onset < b.Onset + b.Duration && b.Onset < a.Onset + a.Duration;
        var ups = events.Where(e => e.HasStem && e.StemUp).ToList();
        var downs = events.Where(e => e.HasStem && !e.StemUp).ToList();
        bool two = ups.Any(u => downs.Any(d => Overlap(u, d)));
        foreach (var e in events)
        {
            if (!two) { e.Voice = 1; continue; }
            if (e.HasStem) e.Voice = e.StemUp ? 1 : 2;
            else if (e.Rest) e.Voice = e.WholeRest ? 1 : e.Y < st.Mid - 0.4 * st.Space ? 1 : e.Y > st.Mid + 0.4 * st.Space ? 2 : 1;
            else
            {
                var other = events.Where(o => o.HasStem && !ReferenceEquals(o, e) && Overlap(o, e)).ToList();
                e.Voice = other.Count == 0 ? 1 : e.Y < other.Average(o => o.Y) ? 1 : 2;
            }
        }
        // Two things at once in one voice (a whole note under moving quarters): the later one moves to a voice of its own
        foreach (int v in events.Select(e => e.Voice).Distinct().ToList())
        {
            var line = events.Where(e => e.Voice == v).OrderBy(e => e.Onset).ToList();
            for (int i = 1; i < line.Count; i++)
                if (line.Take(i).Any(p => p.Voice == v && p.Onset + p.Duration > line[i].Onset && p.Onset != line[i].Onset)) line[i].Voice = v + 2;
        }
    }

    /// <summary>Pitches: the accidental drawn, else the one earlier in the measure, else a tied note's, else the key's.</summary>
    private static void Pitches(List<Ev> events, StaffGeom st, Dictionary<(int Part, int Staff), int> fifthsNow, (int Part, int Staff) where)
    {
        var memory = new Dictionary<int, int>();
        foreach (var h in events.Where(e => !e.Rest).SelectMany(e => e.Heads).OrderBy(h => h.Owner.Onset).ThenBy(h => h.G.X))
        {
            var key = st.Keys.LastOrDefault(k => k.X <= h.G.X);
            if (key != default) fifthsNow[where] = key.Fifths;
            int fifths = fifthsNow.GetValueOrDefault(where);
            if (h.Written is int w) { h.Alter = w; memory[h.Step] = w; }
            else if (h.TieStop && h.TiedFrom != null) h.Alter = h.TiedFrom.Alter;
            else h.Alter = memory.TryGetValue(h.Step, out int m) ? m : KeyAlter(fifths, h.Step);
        }
    }

    private static void AddNotes(PdfPart part, Ev ev, int measure, int staff, int measureLength)
    {
        int voice = ev.Voice + (staff - 1) * 4;
        string type = TypeName(ev.BaseTicks);
        if (ev.Rest)
        {
            part.Notes.Add(new PdfNote
            {
                Measure = measure, Onset = ev.WholeRest ? 0 : ev.Onset, Duration = ev.WholeRest ? measureLength : ev.Duration, Staff = staff, Voice = voice,
                Rest = true, WholeMeasureRest = ev.WholeRest, Type = ev.WholeRest ? "whole" : type, Dots = ev.WholeRest ? 0 : ev.Dots,
                TupletActual = ev.TupletActual, TupletNormal = ev.TupletNormal,
            });
            return;
        }
        bool firstHead = true;
        foreach (var h in ev.Heads.OrderBy(h => h.Step))
        {
            var note = new PdfNote
            {
                Measure = measure, Onset = ev.Onset, Duration = ev.Duration, Staff = staff, Voice = voice, Chord = !firstHead,
                Step = h.Step, Alter = h.Alter, Type = type, Dots = ev.Dots, TupletActual = ev.TupletActual, TupletNormal = ev.TupletNormal,
                TieStart = h.TieStart, TieStop = h.TieStop, StemUp = ev.StemUp,
            };
            if (firstHead) foreach (var (verse, syl) in ev.Lyrics) note.Lyrics[verse] = syl;
            h.Note = note;
            part.Notes.Add(note);
            firstHead = false;
        }
    }
}
