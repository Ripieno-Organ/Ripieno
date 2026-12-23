using System.Globalization;
using System.Xml.Linq;

namespace Ripieno.Player.Engine.Score;

public static partial class MusicXmlEdit
{
    /// <summary>Lengths a note or rest can be written as, in ticks (480 a quarter), longest first: plain and dotted values.</summary>
    private static readonly (int Ticks, string Type, int Dots)[] Values =
    [
        (1920, "whole", 0), (1440, "half", 1), (960, "half", 0), (720, "quarter", 1), (480, "quarter", 0), (360, "eighth", 1),
        (240, "eighth", 0), (180, "16th", 1), (120, "16th", 0), (90, "32nd", 1), (60, "32nd", 0),
    ];

    private static readonly string[] SharpOrder = ["F", "C", "G", "D", "A", "E", "B"];
    private static readonly string[] FlatOrder = ["B", "E", "A", "D", "G", "C", "F"];

    /// <summary>One value of a voice in a bar: a note with the notes of its chord, or a rest. Times in the bar's divisions.</summary>
    private sealed class Group(XElement main, int start, int duration, int staff, int voice)
    {
        public readonly XElement Main = main;
        public readonly List<XElement> Chord = [];
        public readonly int Start = start, Duration = duration, Staff = staff, Voice = voice;
        public int End => Start + Duration;
        public IEnumerable<XElement> All => Chord.Prepend(Main);
    }

    /// <summary>
    /// Writes a note into a voice the way MuseScore does (8 Nov 2026): the new note takes the place of what was there. The
    /// notes it covers are gone with their words, a note it cuts is shortened, what is left of a longer value after it becomes
    /// a rest, so the bar still adds up. <paramref name="tick"/> and <paramref name="noteTicks"/> are on the song's grid (480 a
    /// quarter, as <see cref="EditNote.Tick"/>); the pitch is a written letter and octave, the key signature gives the sharp or
    /// flat. The score comes back as it was when the note does not fit inside one bar, or the voice has no values there.
    /// </summary>
    public static byte[] PutNote(byte[] music, int part, int staff, int voice, long tick, int noteTicks, string step, int octave)
    {
        if (noteTicks <= 0 || step.Length != 1 || "CDEFGAB".IndexOf(step) < 0) return music;
        var doc = StanzaWords.Parse(music);
        var parts = doc.Root!.Elements().Where(e => e.Name.LocalName == "part").ToList();
        if (part < 0 || part >= parts.Count) return music;
        EnsureFineDivisions(doc);

        double divisions = 1;
        long measureStart = 0;
        int fifths = 0;
        foreach (var measure in parts[part].Elements().Where(e => e.Name.LocalName == "measure"))
        {
            int cursor = 0, last = 0, extent = 0;
            var groups = new List<Group>();
            Group? current = null;
            foreach (var el in measure.Elements())
            {
                switch (el.Name.LocalName)
                {
                    case "attributes":
                        if (Child(el, "divisions") is { } dv && double.TryParse(dv.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && d > 0) divisions = d;
                        if (Child(el, "key") is { } key && int.TryParse(Child(key, "fifths")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int f)) fifths = f;
                        break;
                    case "backup": cursor -= Int(Child(el, "duration")); break;
                    case "forward": cursor += Int(Child(el, "duration")); extent = Math.Max(extent, cursor); break;
                    case "note":
                        if (Child(el, "grace") != null) break;
                        bool chord = Child(el, "chord") != null;
                        int duration = Int(Child(el, "duration"));
                        int onset = chord ? last : cursor;
                        if (chord) current?.Chord.Add(el);
                        else groups.Add(current = new Group(el, onset, duration, Int(Child(el, "staff"), 1), Int(Child(el, "voice"), 1)));
                        last = onset;
                        if (!chord) cursor += duration;
                        extent = Math.Max(extent, cursor);
                        break;
                }
            }
            long measureTicks = (long)Math.Round(Math.Max(extent, cursor) * 480 / divisions);
            if (tick >= measureStart && tick < measureStart + measureTicks)
            {
                long offset = tick - measureStart;
                if (offset + noteTicks > measureTicks) return music;
                var mine = groups.Where(g => g.Staff == staff && g.Voice == voice).ToList();
                return Replace(doc, music, mine, divisions, fifths, offset, noteTicks, step, octave) ? StanzaWords.Serialize(doc, music) : music;
            }
            measureStart += measureTicks;
        }
        return music;
    }

    private static bool Replace(XDocument doc, byte[] music, List<Group> voice, double divisions, int fifths, long offset, int noteTicks, string step, int octave)
    {
        double a = offset * divisions / 480, b = (offset + noteTicks) * divisions / 480;
        if (Math.Abs(a - Math.Round(a)) > 1e-6 || Math.Abs(b - Math.Round(b)) > 1e-6) return false;
        int from = (int)Math.Round(a), to = (int)Math.Round(b);
        var covered = voice.Where(g => g.Start < to && g.End > from).OrderBy(g => g.Start).ToList();
        if (covered.Count == 0 || covered[0].Start > from || covered[^1].End < to) return false;
        for (int i = 1; i < covered.Count; i++) if (covered[i].Start != covered[i - 1].End) return false;

        var first = covered[0];
        var ns = first.Main.Name.Namespace;
        var replacement = new List<XElement>();
        if (first.Start < from) replacement.AddRange(Shortened(first, from - first.Start, divisions));
        replacement.Add(NewNote(first.Main, to - from, divisions, fifths, step, octave));
        if (covered[^1].End > to) replacement.AddRange(Rests(first.Main, covered[^1].End - to, divisions));
        first.Main.AddBeforeSelf(replacement);
        foreach (var g in covered)
            foreach (var el in g.All.ToList()) el.Remove();
        return true;
    }

    /// <summary>The first value of a bar cut short where the new note begins: a note keeps its pitch and words, a rest is a shorter rest.</summary>
    private static IEnumerable<XElement> Shortened(Group g, int duration, double divisions)
    {
        if (Child(g.Main, "rest") != null) return Rests(g.Main, duration, divisions);
        var result = new List<XElement>();
        foreach (var source in g.All)
        {
            var copy = new XElement(source);
            foreach (var gone in copy.Elements().Where(e => e.Name.LocalName is "tie" or "beam" or "type" or "dot" or "time-modification").ToList()) gone.Remove();
            if (Child(copy, "notations") is { } notations)
            {
                foreach (var tied in notations.Elements().Where(e => e.Name.LocalName is "tied" or "tuplet").ToList()) tied.Remove();
                if (!notations.HasElements) notations.Remove();
            }
            Child(copy, "duration")!.Value = duration.ToString(CultureInfo.InvariantCulture);
            WriteType(copy, (int)Math.Round(duration * 480 / divisions));
            result.Add(copy);
        }
        return result;
    }

    private static XElement NewNote(XElement like, int duration, double divisions, int fifths, string step, int octave)
    {
        var ns = like.Name.Namespace;
        int index = Array.IndexOf(SharpOrder, step), flatIndex = Array.IndexOf(FlatOrder, step);
        int alter = fifths > 0 && index < fifths ? 1 : fifths < 0 && flatIndex < -fifths ? -1 : 0;
        var pitch = new XElement(ns + "pitch", new XElement(ns + "step", step));
        if (alter != 0) pitch.Add(new XElement(ns + "alter", alter));
        pitch.Add(new XElement(ns + "octave", octave));
        var note = new XElement(ns + "note", pitch, new XElement(ns + "duration", duration));
        if (Child(like, "voice") is { } voice) note.Add(new XElement(voice));
        if (Child(like, "staff") is { } staff) note.Add(new XElement(staff));
        WriteType(note, (int)Math.Round(duration * 480 / divisions));
        return note;
    }

    /// <summary>Rests that fill a length, written with the longest values that fit (a length no value writes gets one untyped rest).</summary>
    private static IEnumerable<XElement> Rests(XElement like, int duration, double divisions)
    {
        var ns = like.Name.Namespace;
        int ticks = (int)Math.Round(duration * 480 / divisions);
        var result = new List<XElement>();
        while (ticks > 0)
        {
            var value = Values.FirstOrDefault(v => v.Ticks <= ticks);
            int take = value.Ticks == 0 ? ticks : value.Ticks;
            var rest = new XElement(ns + "note", new XElement(ns + "rest"), new XElement(ns + "duration", (int)Math.Round(take * divisions / 480)));
            if (Child(like, "voice") is { } voice) rest.Add(new XElement(voice));
            if (Child(like, "staff") is { } staff) rest.Add(new XElement(staff));
            WriteType(rest, take);
            result.Add(rest);
            ticks -= take;
        }
        return result;
    }

    /// <summary>Gives a note the written value (<c>type</c> and dots) of its length, in the place the schema wants it: after the voice.</summary>
    private static void WriteType(XElement note, int ticks)
    {
        foreach (var old in note.Elements().Where(e => e.Name.LocalName is "type" or "dot").ToList()) old.Remove();
        var value = Values.FirstOrDefault(v => v.Ticks == ticks);
        if (value.Ticks == 0) return;
        var ns = note.Name.Namespace;
        var added = new List<XElement> { new(ns + "type", value.Type) };
        for (int i = 0; i < value.Dots; i++) added.Add(new XElement(ns + "dot"));
        var anchor = Child(note, "voice") ?? Child(note, "duration")!;
        anchor.AddAfterSelf(added);
    }

    /// <summary>
    /// A grid fine enough for the shortest value (a 32nd, 60 ticks): a score written with divisions 1 or 3 cannot hold an eighth, so
    /// every <c>divisions</c> and every length of the file is multiplied up to a multiple of 8. The music stays what it was.
    /// </summary>
    private static void EnsureFineDivisions(XDocument doc)
    {
        foreach (var part in doc.Root!.Elements().Where(e => e.Name.LocalName == "part"))
        {
            int factor = 1;
            foreach (var el in part.Descendants().ToList())
            {
                switch (el.Name.LocalName)
                {
                    case "divisions":
                        if (int.TryParse(el.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int d) && d > 0)
                        {
                            factor = 8 / Gcd(d, 8);
                            el.Value = (d * factor).ToString(CultureInfo.InvariantCulture);
                        }
                        else factor = 1;
                        break;
                    case "duration" or "offset" when factor > 1 && el.Parent?.Name.LocalName is "note" or "backup" or "forward" or "direction" or "sound":
                        if (int.TryParse(el.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
                            el.Value = (v * factor).ToString(CultureInfo.InvariantCulture);
                        break;
                }
            }
        }
    }

    private static int Gcd(int a, int b) => b == 0 ? a : Gcd(b, a % b);
}
