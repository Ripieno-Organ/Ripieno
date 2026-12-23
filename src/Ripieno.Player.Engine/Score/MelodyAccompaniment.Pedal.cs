using System.Xml.Linq;
using Ripieno.Player.Engine.Midi;

namespace Ripieno.Player.Engine.Score;

/// <summary>
/// A part for the feet written under a score that has none (17 Nov 2026, user: «qualcosa che è suonato solo con mani,
/// l'aggiunta di note per la pedaliera»): the bass of what the hands play - the lowest note wherever two or more sound -
/// without its quick notes, in the compass of a pedalboard. A part named «Pedale», so the organ sends it to the feet by
/// itself (<see cref="Liturgy.HymnVoicing"/>), seen in the score and changed there like any other staff.
/// </summary>
public static partial class MelodyAccompaniment
{
    public const string PedalPartName = "Pedale";

    /// <summary>The id of the part written here: a pedal staff of the score's own is never taken for it.</summary>
    internal const string PedalId = "P-PedaleRipieno";

    /// <summary>
    /// True when the pedal part written here is a voice of the accompaniment Ripieno wrote (its bass, 25 Nov 2026): it is
    /// written and taken away with it («Accompagnamento…»), not on its own.
    /// </summary>
    public static bool PedalOfAccompaniment(byte[] music) => HasWrittenPedal(music) && HasAccompaniment(music) && CanAccompany(music);

    // The compass of a pedalboard: C2 to D4
    private const int PedalLow = 36, PedalHigh = 62;

    /// <summary>True when the score has the pedal part written here.</summary>
    public static bool HasWrittenPedal(byte[] music) => Parts(StanzaWords.Parse(music).Root!).Any(p => (string?)p.Part.Attribute("id") == PedalId);

    /// <summary>
    /// True when a pedal part can be written: the score has no staff for the feet of its own (a part named for the pedal,
    /// three staves of one part) and is not a Gregorian chant.
    /// </summary>
    public static bool CanAddPedal(byte[] music)
    {
        try
        {
            // Under an accompaniment written here the feet take its bass: that is asked with the accompaniment
            if (HasAccompaniment(music) && CanAccompany(music)) return false;
            var parts = Parts(StanzaWords.Parse(music).Root!).Where(p => (string?)p.Part.Attribute("id") != PedalId).ToList();
            if (parts.Count == 0 || parts.Any(p => p.Name == GabcScore.ChantPartName || Liturgy.HymnVoicing.IsPedalName(p.Name))) return false;
            return !parts.Any(p => p.Part.Descendants().Any(e => e.Name.LocalName == "staves" && (int)Number(e, 1) >= 3));
        }
        catch (Exception ex) when (ex is InvalidDataException or System.Xml.XmlException) { return false; }
    }

    /// <summary>The score with the pedal part written after the others; one written before is replaced.</summary>
    public static byte[] AddPedal(byte[] music)
    {
        if (!CanAddPedal(music)) throw new InvalidDataException(L.T("Questa partitura ha già il suo rigo per la pedaliera."));
        music = RemovePedal(music);
        var doc = StanzaWords.Parse(music);
        var root = doc.Root!;
        var tune = Read(Parts(root)[0].Part);
        var feet = Feet(MusicXmlSong.Read(music), tune);
        if (feet.Count == 0) throw new InvalidDataException(L.T("Non trovo un basso da dare alla pedaliera: il brano è a una voce sola."));
        var ns = root.Name.Namespace;
        AddPart(root, tune, PedalId, PedalPartName, twoStaves: false, (measure, bar) => AddVoice(measure, ns, feet, bar, tune, voice: 1, staff: 1, stem: null));
        return StanzaWords.Serialize(doc, music);
    }

    /// <summary>The score without the pedal part written here; unchanged when there is none.</summary>
    public static byte[] RemovePedal(byte[] music)
    {
        var doc = StanzaWords.Parse(music);
        var mine = Parts(doc.Root!).Where(p => (string?)p.Part.Attribute("id") == PedalId).ToList();
        foreach (var (part, entry, _) in mine)
        {
            part.Remove();
            entry?.Remove();
        }
        return mine.Count > 0 ? StanzaWords.Serialize(doc, music) : music;
    }

    /// <summary>
    /// What the feet play: at every moment the lowest of two or more notes sounding (a line alone is the tune, not a
    /// bass), brought into the pedalboard's compass; a note shorter than half a beat is not played, the one before it lasts on.
    /// </summary>
    private static List<Held> Feet(MidiSong song, Tune tune)
    {
        double unit = (double)tune.Quarter / song.Division;
        var notes = new List<(int Start, int End, int Pitch)>();
        var open = new Dictionary<(int Track, int Pitch), long>();
        foreach (var e in song.Events)
            if (e.Kind == MidiSongEventKind.NoteOn) open[(e.Track, e.Data1)] = e.Tick;
            else if (e.Kind == MidiSongEventKind.NoteOff && open.Remove((e.Track, e.Data1), out long start))
                notes.Add(((int)Math.Round(start * unit), (int)Math.Round(e.Tick * unit), e.Data1));
        var cuts = notes.SelectMany(n => new[] { n.Start, n.End }).Distinct().OrderBy(t => t).ToList();
        int shortest = Math.Max(1, BeatOf(tune.Bars[0], tune.Quarter) / 2);
        var feet = new List<Held>();
        for (int i = 0; i + 1 < cuts.Count; i++)
        {
            int from = cuts[i], to = cuts[i + 1];
            var sounding = notes.Where(n => n.Start <= from && n.End > from).Select(n => n.Pitch).Distinct().ToList();
            if (sounding.Count < 2) continue;
            int pitch = sounding.Min();
            while (pitch > PedalHigh) pitch -= 12;
            while (pitch < PedalLow) pitch += 12;
            bool joins = feet.Count > 0 && feet[^1].End == from;
            if (joins && (feet[^1].Midi == pitch || to - from < shortest)) feet[^1] = feet[^1] with { Length = to - feet[^1].Start };
            else if (to - from >= shortest) feet.Add(new Held(from, to - from, pitch));
        }
        return feet;
    }
}
