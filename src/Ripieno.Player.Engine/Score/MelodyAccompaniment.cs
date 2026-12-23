using System.Globalization;
using System.Xml.Linq;

namespace Ripieno.Player.Engine.Score;

/// <summary>
/// The organ accompaniment of a hymn that came as a bare melody (17 Nov 2026, the tonal half of what
/// <see cref="GabcScore"/> does for Gregorian chant): the key from the signature and the tune, a chord per beat chosen
/// over the whole piece (few changes, on the strong beats, cadences at the phrase ends), then three voices under the
/// melody led as in a hymn book (no parallel fifths or octaves, common tones held). It is written into the score as a
/// part of its own, «Accordi» - alto on a treble staff, tenor and bass on a bass staff - so the organist sees it, hears
/// it and can change it note by note; the melody stays as it was. Not named «Organo»: the organ plays the melody too.
/// </summary>
public static partial class MelodyAccompaniment
{
    public const string PartName = GabcScore.ChordsPartName;

    /// <summary>A sung note: start and length in units (<see cref="Tune.Quarter"/> a quarter), ties merged.</summary>
    private sealed record Sung(int Start, int Length, int Midi)
    {
        public int End => Start + Length;
    }

    private sealed record Bar(int Start, int Length, int Beats, int BeatType, XElement Source);

    private sealed record Tune(List<Sung> Notes, List<Bar> Bars, int Quarter, int Fifths, bool MinorWritten, int Staves, bool Chords, int Voices);

    /// <summary>True when the score already has the part this class writes.</summary>
    public static bool HasAccompaniment(byte[] music) => Parts(StanzaWords.Parse(music).Root!).Any(p => p.Name == PartName);

    /// <summary>
    /// True when the score is a melody alone (one part with notes besides a part written here, one staff, one voice, no
    /// chords): what <see cref="Add"/> can harmonise.
    /// </summary>
    public static bool IsBareMelody(byte[] music)
    {
        try
        {
            var root = StanzaWords.Parse(music).Root!;
            var sung = Parts(root).Where(p => !Written(p.Part, p.Name) && p.Part.Descendants().Any(e => e.Name.LocalName == "pitch")).ToList();
            if (sung.Count != 1 || sung[0].Name == GabcScore.ChantPartName) return false;
            var tune = Read(sung[0].Part);
            return tune is { Staves: 1, Chords: false, Voices: 1 } && tune.Notes.Count >= 4;
        }
        catch (Exception ex) when (ex is InvalidDataException or System.Xml.XmlException) { return false; }
    }

    /// <summary>True for what <see cref="Add"/> can harmonise: a melody alone in bars, or a Gregorian chant.</summary>
    public static bool CanAccompany(byte[] music) => IsBareMelody(music) || GabcScore.CanAccompany(music);

    /// <summary>
    /// The score with the accompaniment written under the melody; one written before is replaced.
    /// </summary>
    /// <param name="pedal">
    /// The feet play too (25 Nov 2026, user: «opzione di inserimento anche della pedaliera, che armonizza anche quella»):
    /// the bass of the harmony goes to a staff of its own, «Pedale», and the hands keep alto and tenor - a voice of the
    /// harmony, not a doubling of what the hands play.
    /// </param>
    public static byte[] Add(byte[] music, bool pedal = false)
    {
        if (GabcScore.CanAccompany(music)) return GabcScore.Accompany(music, pedal);
        if (!IsBareMelody(music)) throw new InvalidDataException(L.T("L'accompagnamento si scrive solo sotto una melodia sola, a una voce."));
        var doc = StanzaWords.Parse(music);
        var root = doc.Root!;
        RemoveFrom(root);
        var melody = Parts(root).First(p => p.Part.Descendants().Any(e => e.Name.LocalName == "pitch"));
        var tune = Read(melody.Part);
        var key = KeyOf(tune);
        var slots = Slots(tune);
        var chords = Choose(slots, tune, key);
        var voices = Lead(slots, chords, key, tune.Notes);
        Write(root, melody.Part, tune, slots, voices, key, pedal);
        return StanzaWords.Serialize(doc, music);
    }

    /// <summary>The key and the chord of every beat as names («G», «Em», «D7»), for the tests and the checks.</summary>
    internal static (string Key, List<string> Chords) Describe(byte[] music)
    {
        var root = StanzaWords.Parse(music).Root!;
        var tune = Read(Parts(root).First(p => !Written(p.Part, p.Name) && p.Part.Descendants().Any(e => e.Name.LocalName == "pitch")).Part);
        var key = KeyOf(tune);
        string[] names = ["C", "C#", "D", "Eb", "E", "F", "F#", "G", "Ab", "A", "Bb", "B"];
        var chords = Choose(Slots(tune), tune, key).Select(h => names[h.Root] + (h.Kind == 1 ? "m" : h.Kind == 2 ? "7" : "")).ToList();
        return (names[key.Tonic] + (key.Minor ? "m" : ""), chords);
    }

    /// <summary>The score without the accompaniment written here (its staff for the feet too); unchanged when there is none.</summary>
    public static byte[] Remove(byte[] music)
    {
        var doc = StanzaWords.Parse(music);
        return RemoveFrom(doc.Root!) ? StanzaWords.Serialize(doc, music) : music;
    }

    /// <summary>True for a part this class wrote: the accompaniment (by its name) or the pedal part (by its id).</summary>
    private static bool Written(XElement part, string name) => name == PartName || (string?)part.Attribute("id") == PedalId;

    private static bool RemoveFrom(XElement root)
    {
        var mine = Parts(root).Where(p => Written(p.Part, p.Name)).ToList();
        foreach (var (part, entry, _) in mine)
        {
            part.Remove();
            entry?.Remove();
        }
        return mine.Count > 0;
    }

    private static List<(XElement Part, XElement? Entry, string Name)> Parts(XElement root)
    {
        var entries = root.Elements().FirstOrDefault(e => e.Name.LocalName == "part-list")?
            .Elements().Where(e => e.Name.LocalName == "score-part").ToDictionary(e => (string?)e.Attribute("id") ?? "") ?? [];
        return root.Elements().Where(e => e.Name.LocalName == "part").Select(p =>
        {
            entries.TryGetValue((string?)p.Attribute("id") ?? "", out var entry);
            return (p, entry, entry == null ? "" : Child(entry, "part-name")?.Value.Trim() ?? "");
        }).ToList();
    }

    /// <summary>The melody on one time line, with its bars as written (a pickup, a short last bar, free bars).</summary>
    private static Tune Read(XElement part)
    {
        // One unit for the whole piece: half the smallest division of a quarter the part writes, so a dotted beat is whole
        int quarter = 2 * part.Descendants().Where(e => e.Name.LocalName == "divisions")
            .Select(e => (int)Math.Round(Number(e, 1))).Where(d => d > 0).DefaultIfEmpty(1).Aggregate(Lcm);
        var notes = new List<Sung>();
        var bars = new List<Bar>();
        double divisions = 1;
        int beats = 4, beatType = 4, fifths = 0, staves = 1, measureStart = 0;
        bool minor = false, chords = false, keyRead = false;
        var voices = new HashSet<string>(StringComparer.Ordinal);
        bool tieOpen = false;
        foreach (var measure in part.Elements().Where(e => e.Name.LocalName == "measure"))
        {
            int cursor = measureStart, extent = measureStart;
            foreach (var el in measure.Elements())
                switch (el.Name.LocalName)
                {
                    case "attributes":
                        if (Child(el, "divisions") is { } dv && Number(dv, 0) > 0) divisions = Number(dv, 1);
                        if (Child(el, "time") is { } time && (int)Number(Child(time, "beats"), 0) > 0 && (int)Number(Child(time, "beat-type"), 0) > 0)
                            (beats, beatType) = ((int)Number(Child(time, "beats"), 4), (int)Number(Child(time, "beat-type"), 4));
                        if (!keyRead && Child(el, "key") is { } k)
                        {
                            fifths = Math.Clamp((int)Number(Child(k, "fifths"), 0), -7, 7);
                            minor = Child(k, "mode")?.Value.Trim() == "minor";
                            keyRead = true;
                        }
                        if (Child(el, "staves") is { } st) staves = Math.Max(staves, (int)Number(st, 1));
                        break;
                    case "backup": cursor -= Units(el); break;
                    case "forward": cursor += Units(el); extent = Math.Max(extent, cursor); break;
                    case "note":
                        if (Child(el, "grace") != null) break;
                        if (Child(el, "chord") != null) { chords = true; break; }
                        int length = Units(el);
                        if (Child(el, "pitch") is { } pitch)
                        {
                            voices.Add(Child(el, "voice")?.Value.Trim() ?? "1");
                            staves = Math.Max(staves, (int)Number(Child(el, "staff"), 1));
                            int midi = MidiOf(pitch);
                            var ties = el.Elements().Where(e => e.Name.LocalName == "tie").Select(e => (string?)e.Attribute("type")).ToList();
                            if (tieOpen && notes.Count > 0 && notes[^1].Midi == midi && notes[^1].End == cursor)
                                notes[^1] = notes[^1] with { Length = notes[^1].Length + length };
                            else if (length > 0) notes.Add(new Sung(cursor, length, midi));
                            tieOpen = ties.Contains("start");
                        }
                        cursor += length;
                        extent = Math.Max(extent, cursor);
                        break;
                }
            int end = Math.Max(extent, cursor);
            bars.Add(new Bar(measureStart, end - measureStart, beats, beatType, measure));
            measureStart = end;
        }
        return new Tune(notes, bars, quarter, fifths, minor, staves, chords, voices.Count);

        int Units(XElement el) => (int)Math.Round(Number(Child(el, "duration"), 0) * quarter / divisions);
    }

    private static int Lcm(int a, int b)
    {
        int x = a, y = b;
        while (y != 0) (x, y) = (y, x % y);
        return a / x * b;
    }

    private static readonly int[] StepSemitone = [0, 2, 4, 5, 7, 9, 11];   // C D E F G A B

    private static int MidiOf(XElement pitch)
    {
        string letter = Child(pitch, "step")?.Value.Trim() ?? "C";
        int step = StepSemitone[Math.Max(0, "CDEFGAB".IndexOf(letter.Length > 0 ? letter[0] : 'C'))];
        return ((int)Number(Child(pitch, "octave"), 4) + 1) * 12 + step + (int)Math.Round(Number(Child(pitch, "alter"), 0));
    }

    private static XElement? Child(XElement el, string name) => el.Elements().FirstOrDefault(e => e.Name.LocalName == name);

    private static double Number(XElement? el, double fallback) =>
        el != null && double.TryParse(el.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : fallback;

    private static int Pc(int pitch) => ((pitch % 12) + 12) % 12;
}
