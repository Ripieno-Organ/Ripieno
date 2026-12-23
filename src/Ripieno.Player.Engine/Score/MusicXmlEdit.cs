using System.Globalization;
using System.Xml.Linq;

namespace Ripieno.Player.Engine.Score;

/// <summary>
/// A note of a MusicXML score as the canto editor sees it (8 Nov 2026): <see cref="Index"/> is its place among every
/// <c>note</c> element of the file, the handle every edit takes. <see cref="Onset"/> and <see cref="Duration"/> are in the
/// score's divisions, from the start of its bar; <see cref="Midi"/> is -1 for a rest.
/// </summary>
/// <param name="Tick">Where the note starts in the song <see cref="Ripieno.Player.Engine.Midi.MusicXmlSong"/> makes of the file (480 ticks a quarter).</param>
public sealed record EditNote(int Index, int Part, int Measure, int Staff, int Voice, int Onset, int Duration, bool Rest, int Midi, string Lyric, long Tick = 0);

/// <summary>
/// Changes to the notes of a hymn's MusicXML, one at a time, the file stays as it is in everything else (words, ties of
/// the other notes, layout). Every method takes the score as bytes (a loose file or a compressed .mxl) and gives the new
/// bytes: the editor keeps the old ones for undo. The words are edited with <see cref="StanzaWords"/>.
/// </summary>
public static partial class MusicXmlEdit
{
    private const int TicksPerQuarter = 480;   // MusicXmlSong's grid
    private static readonly string[] SharpSteps = ["C", "C", "D", "D", "E", "F", "F", "G", "G", "A", "A", "B"];
    private static readonly int[] SharpAlter = [0, 1, 0, 1, 0, 0, 1, 0, 1, 0, 1, 0];
    private static readonly string[] FlatSteps = ["C", "D", "D", "E", "E", "F", "G", "G", "A", "A", "B", "B"];
    private static readonly int[] FlatAlter = [0, -1, 0, -1, 0, 0, -1, 0, -1, 0, -1, 0];
    private static readonly int[] StepSemitone = [0, 2, 4, 5, 7, 9, 11];   // C D E F G A B

    /// <summary>Every note of the score, in the order of the file.</summary>
    public static IReadOnlyList<EditNote> Notes(byte[] music)
    {
        var doc = StanzaWords.Parse(music);
        var result = new List<EditNote>();
        int index = 0, part = 0;
        foreach (var p in doc.Root!.Elements().Where(e => e.Name.LocalName == "part"))
        {
            double divisions = 1;
            long measureStart = 0;
            foreach (var measure in p.Elements().Where(e => e.Name.LocalName == "measure"))
            {
                int number = int.TryParse((string?)measure.Attribute("number"), out int n) ? n : 0;
                int cursor = 0, last = 0, extent = 0;
                foreach (var el in measure.Elements())
                {
                    switch (el.Name.LocalName)
                    {
                        case "attributes":
                            if (Child(el, "divisions") is { } dv && double.TryParse(dv.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && d > 0) divisions = d;
                            break;
                        case "backup": cursor -= Int(Child(el, "duration")); break;
                        case "forward": cursor += Int(Child(el, "duration")); extent = Math.Max(extent, cursor); break;
                        case "note":
                            bool grace = Child(el, "grace") != null, chord = Child(el, "chord") != null;
                            int duration = Int(Child(el, "duration"));
                            int onset = chord ? last : cursor;
                            if (!grace)
                            {
                                result.Add(new EditNote(index, part, number, Int(Child(el, "staff"), 1), Int(Child(el, "voice"), 1), onset, duration,
                                    Child(el, "rest") != null, Child(el, "pitch") is { } pitch ? MidiOf(pitch) : -1, SyllableOf(el),
                                    measureStart + (long)Math.Round(onset * TicksPerQuarter / divisions)));
                                last = onset;
                                if (!chord) cursor += duration;
                                extent = Math.Max(extent, cursor);
                            }
                            index++;
                            break;
                    }
                }
                // The next bar starts where this one reached furthest (the same rule the song reader follows)
                measureStart += (long)Math.Round(Math.Max(extent, cursor) * TicksPerQuarter / divisions);
            }
            part++;
        }
        return result;
    }

    /// <summary>Gives the note this pitch (a rest becomes a note of the same length). Sharps or flats follow the key of the score.</summary>
    public static byte[] SetPitch(byte[] music, int index, int midi)
    {
        var doc = StanzaWords.Parse(music);
        var note = NoteAt(doc, index);
        bool flats = Fifths(note) < 0;
        WritePitch(note, midi, flats);
        return StanzaWords.Serialize(doc, music);
    }

    /// <summary>Moves the note up or down by <paramref name="semitones"/>; a rest is left as it is.</summary>
    public static byte[] Shift(byte[] music, int index, int semitones)
    {
        var doc = StanzaWords.Parse(music);
        var note = NoteAt(doc, index);
        if (Child(note, "pitch") is not { } pitch) return music;
        WritePitch(note, Math.Clamp(MidiOf(pitch) + semitones, 12, 120), Fifths(note) < 0);
        return StanzaWords.Serialize(doc, music);
    }

    /// <summary>
    /// Takes the sound out of a note, its length stays (the bar still adds up). A note of a chord is taken out altogether,
    /// the others of the chord go on. The words of the note go with it.
    /// </summary>
    public static byte[] ToRest(byte[] music, int index)
    {
        var doc = StanzaWords.Parse(music);
        var note = NoteAt(doc, index);
        if (Child(note, "rest") != null) return music;
        if (Child(note, "chord") != null) { note.Remove(); return StanzaWords.Serialize(doc, music); }
        // The next note of the chord now begins it: it takes this one's place in the order
        if (note.ElementsAfterSelf().FirstOrDefault() is { } next && next.Name.LocalName == "note" && Child(next, "chord") is { } mark)
        {
            mark.Remove();
            note.Remove();
            return StanzaWords.Serialize(doc, music);
        }
        var ns = note.Name.Namespace;
        foreach (var gone in note.Elements().Where(e => e.Name.LocalName is "pitch" or "unpitched" or "accidental" or "tie" or "notations" or "lyric" or "beam" or "stem").ToList())
            gone.Remove();
        Child(note, "duration")!.AddBeforeSelf(new XElement(ns + "rest"));
        return StanzaWords.Serialize(doc, music);
    }

    // ------------------------------------------------------------------ helpers

    private static XElement NoteAt(XDocument doc, int index)
    {
        int i = 0;
        foreach (var note in doc.Root!.Descendants().Where(e => e.Name.LocalName == "note"))
            if (i++ == index) return note;
        throw new ArgumentOutOfRangeException(nameof(index), "Nella partitura non c'è questa nota.");
    }

    /// <summary>The key signature in force where the note is: the last <c>fifths</c> before it in its part.</summary>
    private static int Fifths(XElement note)
    {
        var part = note.Ancestors().First(a => a.Name.LocalName == "part");
        int fifths = 0;
        foreach (var el in part.Descendants())
        {
            if (ReferenceEquals(el, note)) break;
            if (el.Name.LocalName == "fifths" && int.TryParse(el.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int f)) fifths = f;
        }
        return fifths;
    }

    private static void WritePitch(XElement note, int midi, bool flats)
    {
        var ns = note.Name.Namespace;
        int pc = ((midi % 12) + 12) % 12, octave = midi / 12 - 1;
        string step = (flats ? FlatSteps : SharpSteps)[pc];
        int alter = (flats ? FlatAlter : SharpAlter)[pc];
        var pitch = new XElement(ns + "pitch", new XElement(ns + "step", step));
        if (alter != 0) pitch.Add(new XElement(ns + "alter", alter));
        pitch.Add(new XElement(ns + "octave", octave));
        if (Child(note, "pitch") is { } old) { old.ReplaceWith(pitch); }
        else if (Child(note, "rest") is { } rest) { rest.ReplaceWith(pitch); }
        else Child(note, "duration")!.AddBeforeSelf(pitch);
        // An accidental written for the old pitch no longer says the truth: the reader works it out from the pitch
        Child(note, "accidental")?.Remove();
    }

    private static int MidiOf(XElement pitch)
    {
        string letter = Child(pitch, "step")?.Value ?? "C";
        int step = StepSemitone[Math.Max(0, "CDEFGAB".IndexOf(letter.Length > 0 ? letter[0] : 'C'))];
        int alter = (int)Math.Round(double.TryParse(Child(pitch, "alter")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double a) ? a : 0);
        int octave = Int(Child(pitch, "octave"), 4);
        return (octave + 1) * 12 + step + alter;
    }

    private static string SyllableOf(XElement note) =>
        string.Concat(note.Elements().Where(e => e.Name.LocalName == "lyric").Take(1).SelectMany(l => l.Elements().Where(e => e.Name.LocalName == "text")).Select(t => t.Value));

    private static XElement? Child(XElement el, string name) => el.Elements().FirstOrDefault(e => e.Name.LocalName == name);

    private static int Int(XElement? el, int fallback = 0) =>
        el != null && int.TryParse(el.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : fallback;
}
