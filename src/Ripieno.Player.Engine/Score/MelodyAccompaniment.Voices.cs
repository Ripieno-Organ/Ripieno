using System.Globalization;
using System.Xml.Linq;

namespace Ripieno.Player.Engine.Score;

public static partial class MelodyAccompaniment
{
    /// <summary>The three voices under the melody on one beat, as MIDI notes.</summary>
    private sealed record Voicing(int Bass, int Tenor, int Alto, double Own);

    /// <summary>A written note of one voice: units from the start of the piece.</summary>
    private sealed record Held(int Start, int Length, int Midi)
    {
        public int End => Start + Length;
    }

    /// <summary>
    /// Alto, tenor and bass of every beat, chosen together over the piece: each chord complete and well spaced under the
    /// melody, each voice moving as little as it can, no two voices in parallel fifths or octaves, the seventh falling.
    /// </summary>
    private static Voicing[] Lead(List<Slot> slots, Harmony[] chords, Key key, List<Sung> melody)
    {
        int n = slots.Count;
        var options = new List<Voicing>[n];
        var top = new (int First, int Last)?[n];
        int ceiling = 72, leading = (key.Tonic + 11) % 12;
        for (int k = 0; k < n; k++)
        {
            // A beat where the singers rest keeps the room of the beat before
            var sung = slots[k].Notes.Select(i => melody[i].Midi).ToList();
            if (sung.Count > 0)
            {
                ceiling = sung.Min();
                top[k] = (sung[0], sung[^1]);
            }
            options[k] = Options(chords[k], ceiling, sung, leading, firm: slots[k].Cadence || slots[k].Final || k == 0);
        }
        var cost = new double[n][];
        var from = new int[n][];
        for (int k = 0; k < n; k++)
        {
            cost[k] = new double[options[k].Count];
            from[k] = new int[options[k].Count];
            for (int c = 0; c < options[k].Count; c++)
            {
                var v = options[k][c];
                if (k == 0) { cost[k][c] = v.Own; continue; }
                double best = double.MaxValue;
                for (int b = 0; b < options[k - 1].Count; b++)
                {
                    double x = cost[k - 1][b] + Move(options[k - 1][b], v, top[k - 1]?.Last, top[k]?.First, chords[k - 1], chords[k]);
                    if (x < best) { best = x; from[k][c] = b; }
                }
                cost[k][c] = best + v.Own;
            }
        }
        var path = new Voicing[n];
        int at = Enumerable.Range(0, options[n - 1].Count).MinBy(c => cost[n - 1][c]);
        for (int k = n - 1; k >= 0; k--)
        {
            path[k] = options[k][at];
            if (k > 0) at = from[k][at];
        }
        return path;
    }

    /// <summary>Every way to set the chord under the melody: bass on the root (or the third, at a price), tenor and alto above it.</summary>
    private static List<Voicing> Options(Harmony h, int ceiling, List<int> sung, int leading, bool firm)
    {
        var result = new List<Voicing>();
        var sungTones = sung.Where(h.Has).Select(Pc).ToHashSet();
        int seventh = h.Kind == 2 ? h.Tones[3] : -1;
        for (int bass = 40; bass <= 60; bass++)
        {
            int bassPc = Pc(bass);
            if (bassPc != h.Root && bassPc != h.Third) continue;
            for (int alto = Math.Min(52, ceiling - 4); alto < ceiling; alto++)
            {
                if (!h.Has(alto)) continue;
                for (int tenor = Math.Max(45, bass + 1); tenor < alto; tenor++)
                {
                    if (!h.Has(tenor) || alto - tenor > 12) continue;
                    var tones = new[] { bassPc, Pc(tenor), Pc(alto) };
                    bool Sounds(int pc) => Array.IndexOf(tones, pc) >= 0 || sungTones.Contains(pc);
                    int Times(int pc) => tones.Count(x => x == pc) + (sungTones.Contains(pc) ? 1 : 0);
                    double own = 0;
                    if (!Sounds(h.Root)) own += 3;
                    if (!Sounds(h.Third)) own += 3;
                    if (!Sounds(h.Tones[2])) own += h.Kind == 2 ? 0.2 : 0.6;
                    if (seventh >= 0 && !Sounds(seventh)) own += 1.5;
                    if (h.Kind == 0 && Times(h.Third) >= 2) own += 1;
                    if (Times(leading) >= 2 && h.Has(leading)) own += 3;
                    if (seventh >= 0 && Times(seventh) >= 2) own += 2;
                    if (bassPc == h.Third) own += firm ? 3 : 0.7;
                    if (sung.Count > 0 && sung[0] - alto > 12) own += 1.5;
                    if (alto - tenor > 9) own += 0.3;
                    if (tenor - bass > 19) own += 0.5;
                    if (bass < 41) own += 0.5;
                    if (tenor < 48) own += 0.4;
                    result.Add(new Voicing(bass, tenor, alto, own));
                }
            }
        }
        if (result.Count > 0) return result;
        // A melody too low for three voices under it: the bass alone, doubled an octave above where there is room
        int root = Enumerable.Range(36, 12).First(x => Pc(x) == h.Root);
        return [new Voicing(root, root, root, 5)];
    }

    /// <summary>The price of going from one setting to the next.</summary>
    private static double Move(Voicing a, Voicing b, int? topA, int? topB, Harmony ha, Harmony hb)
    {
        double cost = 0.25 * (Math.Abs(a.Alto - b.Alto) + Math.Abs(a.Tenor - b.Tenor)) + 0.08 * Math.Abs(a.Bass - b.Bass);
        if (Math.Abs(a.Bass - b.Bass) is > 7 and not 12) cost += 0.5;
        if (ha == hb) return cost + (a.Bass == b.Bass && a.Tenor == b.Tenor && a.Alto == b.Alto ? 0 : 0.6);
        int[] x = topA is { } s1 && topB is { } s2 ? [s1, a.Alto, a.Tenor, a.Bass] : [a.Alto, a.Tenor, a.Bass];
        int[] y = topA is not null && topB is { } t2 ? [t2, b.Alto, b.Tenor, b.Bass] : [b.Alto, b.Tenor, b.Bass];
        for (int i = 0; i < x.Length; i++)
            for (int j = i + 1; j < x.Length; j++)
            {
                int di = y[i] - x[i], dj = y[j] - x[j];
                if (di == 0 || dj == 0 || Math.Sign(di) != Math.Sign(dj)) continue;
                int before = Pc(x[i] - x[j]), after = Pc(y[i] - y[j]);
                if (before == after && before is 0 or 7) cost += 4;                                   // parallel octaves and fifths
                else if (x.Length == 4 && i == 0 && j == 3 && after is 0 or 7 && Math.Abs(di) > 2) cost += 0.8;   // reached by a leap of the melody
            }
        if (b.Alto < a.Tenor || b.Tenor > a.Alto) cost += 1;
        // The seventh of a dominant falls by step
        if (ha.Kind == 2)
        {
            int seventh = ha.Tones[3];
            if (Pc(a.Alto) == seventh && a.Alto - b.Alto is not (1 or 2)) cost += 1.5;
            if (Pc(a.Tenor) == seventh && a.Tenor - b.Tenor is not (1 or 2)) cost += 1.5;
        }
        return cost;
    }

    /// <summary>
    /// One voice as the notes to write: a pitch that stays is held (also when the chord changes around it), struck again
    /// where a phrase begins; the voice is silent where the singers are (rests of half a beat or more, before and after the tune).
    /// </summary>
    private static List<Held> Hold(List<Slot> slots, Voicing[] voices, Func<Voicing, int> pick, List<(int From, int To)> sounding)
    {
        var held = new List<Held>();
        for (int k = 0; k < slots.Count; k++)
            foreach (var (from, to) in sounding)
            {
                int start = Math.Max(from, slots[k].Start), end = Math.Min(to, slots[k].End);
                if (end <= start) continue;
                int midi = pick(voices[k]);
                if (held.Count > 0 && held[^1].End == start && held[^1].Midi == midi && !(slots[k].PhraseStart && start == slots[k].Start))
                    held[^1] = held[^1] with { Length = end - held[^1].Start };
                else held.Add(new Held(start, end - start, midi));
            }
        return held;
    }

    private static void Write(XElement root, XElement melody, Tune tune, List<Slot> slots, Voicing[] voices, Key key, bool pedal)
    {
        var ns = root.Name.Namespace;
        // Where the singers sing: their notes, joined over rests shorter than half a beat
        int beat = Math.Max(1, BeatOf(tune.Bars[0], tune.Quarter));
        var sounding = new List<(int From, int To)>();
        foreach (var n in tune.Notes)
            if (sounding.Count > 0 && n.Start - sounding[^1].To < Math.Max(1, beat / 2)) sounding[^1] = (sounding[^1].From, Math.Max(sounding[^1].To, n.End));
            else sounding.Add((n.Start, n.End));
        var alto = Hold(slots, voices, v => v.Alto, sounding);
        var tenor = Hold(slots, voices, v => v.Tenor, sounding);
        var bass = Hold(slots, voices, v => v.Bass, sounding);

        AddPart(root, tune, NewId(root), PartName, twoStaves: true, (measure, bar) =>
        {
            AddVoice(measure, ns, alto, bar, tune, voice: 1, staff: 1, stem: null);
            measure.Add(new XElement(ns + "backup", new XElement(ns + "duration", bar.Length)));
            AddVoice(measure, ns, tenor, bar, tune, voice: 2, staff: 2, stem: pedal ? null : "up");
            if (pedal) return;
            measure.Add(new XElement(ns + "backup", new XElement(ns + "duration", bar.Length)));
            AddVoice(measure, ns, bass, bar, tune, voice: 3, staff: 2, stem: "down");
        });
        if (!pedal) return;
        // The bass for the feet, in the compass of a pedalboard
        var feet = bass.Select(n =>
        {
            int pitch = n.Midi;
            while (pitch > PedalHigh) pitch -= 12;
            while (pitch < PedalLow) pitch += 12;
            return n with { Midi = pitch };
        }).ToList();
        AddPart(root, tune, PedalId, PedalPartName, twoStaves: false, (measure, bar) => AddVoice(measure, ns, feet, bar, tune, voice: 1, staff: 1, stem: null));
    }

    private static string NewId(XElement root)
    {
        var ids = root.Elements().Where(e => e.Name.LocalName == "part").Select(e => (string?)e.Attribute("id")).ToHashSet();
        return Enumerable.Range(2, 100).Select(i => "P" + i.ToString(CultureInfo.InvariantCulture)).First(x => !ids.Contains(x));
    }

    /// <summary>
    /// A new part after the others, with the bars of the melody (their numbers, key and time changes, repeats) and what
    /// <paramref name="fill"/> writes in each: one bass staff, or a treble and a bass staff.
    /// </summary>
    private static void AddPart(XElement root, Tune tune, string id, string name, bool twoStaves, Action<XElement, Bar> fill)
    {
        var ns = root.Name.Namespace;
        var list = root.Elements().First(e => e.Name.LocalName == "part-list");
        list.Add(new XElement(ns + "score-part", new XAttribute("id", id), new XElement(ns + "part-name", name)));
        var part = new XElement(ns + "part", new XAttribute("id", id));
        bool first = true;
        foreach (var bar in tune.Bars)
        {
            var measure = new XElement(ns + "measure", bar.Source.Attributes());
            var written = bar.Source.Elements().Where(e => e.Name.LocalName == "attributes").ToList();
            var keys = written.Select(a => Child(a, "key")).FirstOrDefault(x => x != null);
            var time = written.Select(a => Child(a, "time")).FirstOrDefault(x => x != null);
            if (first || keys != null || time != null)
            {
                var attributes = new XElement(ns + "attributes");
                if (first) attributes.Add(new XElement(ns + "divisions", tune.Quarter));
                if (keys != null) attributes.Add(new XElement(keys));
                if (time != null) attributes.Add(new XElement(time));
                if (first && twoStaves)
                    attributes.Add(new XElement(ns + "staves", 2),
                        new XElement(ns + "clef", new XAttribute("number", 1), new XElement(ns + "sign", "G"), new XElement(ns + "line", 2)),
                        new XElement(ns + "clef", new XAttribute("number", 2), new XElement(ns + "sign", "F"), new XElement(ns + "line", 4)));
                else if (first) attributes.Add(new XElement(ns + "clef", new XElement(ns + "sign", "F"), new XElement(ns + "line", 4)));
                measure.Add(attributes);
                first = false;
            }
            foreach (var barline in bar.Source.Elements().Where(e => e.Name.LocalName == "barline" && (string?)e.Attribute("location") == "left"))
                measure.Add(new XElement(barline));
            if (bar.Length > 0) fill(measure, bar);
            foreach (var barline in bar.Source.Elements().Where(e => e.Name.LocalName == "barline" && (string?)e.Attribute("location") != "left"))
                measure.Add(new XElement(barline));
            part.Add(measure);
        }
        root.Elements().Last(e => e.Name.LocalName == "part").AddAfterSelf(part);
    }

    /// <summary>One voice inside a bar: its notes cut at the bar lines and tied over them, rests elsewhere.</summary>
    private static void AddVoice(XElement measure, XNamespace ns, List<Held> notes, Bar bar, Tune tune, int voice, int staff, string? stem)
    {
        int end = bar.Start + bar.Length, at = bar.Start;
        foreach (var n in notes.Where(n => n.Start < end && n.End > bar.Start))
        {
            int from = Math.Max(n.Start, bar.Start), to = Math.Min(n.End, end);
            if (from > at) AddPieces(measure, ns, from - at, null, tune, voice, staff, stem, false, false);
            AddPieces(measure, ns, to - from, n.Midi, tune, voice, staff, stem, tiedIn: n.Start < from, tiedOut: n.End > to);
            at = to;
        }
        if (end > at) AddPieces(measure, ns, end - at, null, tune, voice, staff, stem, false, false);
    }

    private static void AddPieces(XElement measure, XNamespace ns, int length, int? midi, Tune tune, int voice, int staff, string? stem, bool tiedIn, bool tiedOut)
    {
        int q = tune.Quarter;
        var values = new List<(int Length, string Type, bool Dot)> { (4 * q, "whole", false), (3 * q, "half", true), (2 * q, "half", false) };
        if (q % 2 == 0) values.Add((3 * q / 2, "quarter", true));
        values.Add((q, "quarter", false));
        if (q % 4 == 0) values.Add((3 * q / 4, "eighth", true));
        if (q % 2 == 0) values.Add((q / 2, "eighth", false));
        if (q % 4 == 0) values.Add((q / 4, "16th", false));
        if (q % 8 == 0) values.Add((q / 8, "32nd", false));
        var pieces = new List<(int Length, string Type, bool Dot)>();
        for (int left = length; left > 0;)
        {
            var v = values.FirstOrDefault(x => x.Length <= left);
            if (v.Length == 0) v = (left, "32nd", false);   // shorter than anything written: its length is still right
            pieces.Add(v);
            left -= v.Length;
        }
        for (int i = 0; i < pieces.Count; i++)
        {
            var note = new XElement(ns + "note");
            bool tieIn = midi != null && (tiedIn || i > 0), tieOut = midi != null && (tiedOut || i < pieces.Count - 1);
            if (midi is { } pitch)
            {
                var (step, alter, octave) = Spell(pitch, tune.Fifths);
                var written = new XElement(ns + "pitch", new XElement(ns + "step", step));
                if (alter != 0) written.Add(new XElement(ns + "alter", alter));
                written.Add(new XElement(ns + "octave", octave));
                note.Add(written);
            }
            else note.Add(new XElement(ns + "rest"));
            note.Add(new XElement(ns + "duration", pieces[i].Length));
            if (tieIn) note.Add(new XElement(ns + "tie", new XAttribute("type", "stop")));
            if (tieOut) note.Add(new XElement(ns + "tie", new XAttribute("type", "start")));
            note.Add(new XElement(ns + "voice", voice), new XElement(ns + "type", pieces[i].Type));
            if (pieces[i].Dot) note.Add(new XElement(ns + "dot"));
            if (midi != null && stem != null) note.Add(new XElement(ns + "stem", stem));
            note.Add(new XElement(ns + "staff", staff));
            if (tieIn || tieOut)
            {
                var tied = new XElement(ns + "notations");
                if (tieIn) tied.Add(new XElement(ns + "tied", new XAttribute("type", "stop")));
                if (tieOut) tied.Add(new XElement(ns + "tied", new XAttribute("type", "start")));
                note.Add(tied);
            }
            measure.Add(note);
        }
    }

    private static readonly int[] MajorScale = [0, 2, 4, 5, 7, 9, 11];

    /// <summary>
    /// The name of a pitch in the key of the signature: the notes of the scale as the signature writes them, a raised note
    /// (the leading note of the minor, of the dominant, of the second degree) as a sharp of the degree below, the others
    /// as a flat of the degree above. So D minor gets C sharp, not D flat.
    /// </summary>
    internal static (string Step, int Alter, int Octave) Spell(int midi, int fifths)
    {
        int tonic = Pc(fifths * 7), tonicLetter = ((fifths * 4) % 7 + 7) % 7, pc = Pc(midi);
        int offset = (pc - tonic + 12) % 12;
        int degree = Array.IndexOf(MajorScale, offset), shift = 0;
        if (degree < 0)
        {
            shift = offset is 1 or 6 or 8 ? 1 : -1;
            degree = Array.IndexOf(MajorScale, (offset - shift + 12) % 12);
        }
        int letter = (tonicLetter + degree) % 7;
        int alter = ((pc - StepSemitone[letter]) % 12 + 18) % 12 - 6;
        return ("CDEFGAB"[letter].ToString(), alter, (midi - alter) / 12 - 1);
    }
}
