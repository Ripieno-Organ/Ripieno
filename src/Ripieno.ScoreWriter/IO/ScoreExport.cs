using System.Text;
using Ripieno.ScoreWriter.Model;
using Ripieno.ScoreWriter.Playback;

namespace Ripieno.ScoreWriter.IO;

/// <summary>
/// What the «Editor partiture» gives out besides its own MusicXML (4 Dec 2026, user: every MuseScore feature): a part with
/// only some staves (the voice alone, the organ alone), a standard MIDI file played as the organ plays it (repeats, voltas,
/// fermatas, rit.), and the words of every stanza as plain text for the choir.
/// </summary>
public static class ScoreExport
{
    /// <summary>The kinds of part that can be printed apart.</summary>
    public enum PartKind { Voices, Organ }

    /// <summary>The staves of a part: the sung ones (melody and choir) or the organ's (every other staff).</summary>
    public static List<int> StavesOf(Score sc, PartKind kind) =>
        Enumerable.Range(0, sc.Staves.Count).Where(s => sc.IsSung(s) == (kind == PartKind.Voices)).ToList();

    /// <summary>A copy of <paramref name="sc"/> with only the staves <paramref name="keep"/>; null when none would be left.</summary>
    public static Score? Part(Score sc, IReadOnlyCollection<int> keep)
    {
        if (keep.Count == 0) return null;
        var part = sc.Clone();
        for (int s = part.Staves.Count - 1; s >= 0; s--)
            if (!keep.Contains(s)) part.RemoveStaff(s);
        return part.Staves.Count == 0 ? null : part;
    }

    // ---------- MIDI ----------

    /// <summary>
    /// A standard MIDI file (format 1): a tempo track, then one track per staff (named after it) with the score's organ sound
    /// (General MIDI program <see cref="Score.MidiProgram"/>), the keys exactly as <see cref="ScorePlayer"/> plays them.
    /// The channels are Ripieno's own when it plays a MIDI file (channel n = the organ's keyboard n, the pedalboard first):
    /// the pedal staff on channel 1, every other staff on channel 2 = Manual I, as the editor sounds them.
    /// </summary>
    public static byte[] Midi(Score sc)
    {
        var keys = ScorePlayer.Timeline(sc, 0, out _);
        using var file = new MemoryStream();
        Chunk(file, "MThd", w =>
        {
            Be16(w, 1);
            Be16(w, sc.Staves.Count + 1);
            Be16(w, Dur.Divisions);
        });
        Chunk(file, "MTrk", w =>
        {
            Meta(w, 0, 0x03, Encoding.UTF8.GetBytes(sc.Title));
            int us = 60_000_000 / Math.Max(20, sc.Tempo);
            Meta(w, 0, 0x51, [(byte)(us >> 16), (byte)(us >> 8), (byte)us]);
            var time = sc.Measures.Count > 0 ? sc.TimeAt(0) : new TimeSig();
            Meta(w, 0, 0x58, [(byte)time.Beats, (byte)Math.Log2(time.BeatType), 24, 8]);
            if (sc.Measures.Count > 0)
            {
                int fifths = sc.KeyAt(0);
                Meta(w, 0, 0x59, [(byte)(sbyte)fifths, 0]);
            }
            Meta(w, 0, 0x2F, []);
        });
        int pedal = sc.OrganStaves().Pedal;
        for (int s = 0; s < sc.Staves.Count; s++)
        {
            int channel = s == pedal ? 0 : 1;
            int staff = s;
            Chunk(file, "MTrk", w =>
            {
                string name = string.IsNullOrWhiteSpace(sc.Staves[staff].Name) ? $"Rigo {staff + 1}" : sc.Staves[staff].Name;
                Meta(w, 0, 0x03, Encoding.UTF8.GetBytes(name));
                Delta(w, 0);
                w.WriteByte((byte)(0xC0 | channel));
                w.WriteByte((byte)Math.Clamp(sc.MidiProgram, 0, 127));
                long last = 0;
                foreach (var k in keys.Where(k => k.Staff == staff))
                {
                    Delta(w, k.Tick - last);
                    last = k.Tick;
                    w.WriteByte((byte)((k.On ? 0x90 : 0x80) | channel));
                    w.WriteByte((byte)Math.Clamp(k.Midi, 0, 127));
                    w.WriteByte(k.On ? (byte)80 : (byte)0);
                }
                Meta(w, 0, 0x2F, []);
            });
        }
        return file.ToArray();
    }

    private static void Chunk(Stream file, string id, Action<Stream> body)
    {
        using var data = new MemoryStream();
        body(data);
        file.Write(Encoding.ASCII.GetBytes(id));
        int n = (int)data.Length;
        file.Write([(byte)(n >> 24), (byte)(n >> 16), (byte)(n >> 8), (byte)n]);
        data.Position = 0;
        data.CopyTo(file);
    }

    private static void Be16(Stream w, int v) { w.WriteByte((byte)(v >> 8)); w.WriteByte((byte)v); }

    private static void Meta(Stream w, long delta, byte type, byte[] data)
    {
        Delta(w, delta);
        w.WriteByte(0xFF);
        w.WriteByte(type);
        Delta(w, data.Length);
        w.Write(data);
    }

    /// <summary>A variable-length quantity, as MIDI files write their times and lengths.</summary>
    private static void Delta(Stream w, long value)
    {
        var bytes = new Stack<byte>();
        bytes.Push((byte)(value & 0x7F));
        while ((value >>= 7) > 0) bytes.Push((byte)(0x80 | (value & 0x7F)));
        foreach (byte b in bytes) w.WriteByte(b);
    }

    // ---------- the words for the choir ----------

    /// <summary>
    /// The words of every stanza, in order, as one would print them for the choir: the syllables joined into words
    /// («glo-» + «ria» = «gloria», «mi‿ap» = «mi ap»), from the sung staves first (each stanza from the staff that has most
    /// of it), else from any staff with words.
    /// </summary>
    public static List<string> Stanzas(Score sc)
    {
        var order = Enumerable.Range(0, sc.Staves.Count).OrderBy(s => sc.IsSung(s) ? 0 : 1).ToList();
        int verses = sc.Measures.SelectMany(m => m.Staves).SelectMany(sm => Enumerable.Range(0, StaffMeasure.VoiceCount).SelectMany(sm.Voice))
            .Select(e => e.Lyrics.Count).DefaultIfEmpty(0).Max();
        var stanzas = new List<string>();
        for (int verse = 0; verse < verses; verse++)
        {
            string best = "";
            foreach (int s in order)
                for (int v = 0; v < StaffMeasure.VoiceCount; v++)
                {
                    string text = Words(sc, s, v, verse);
                    if (text.Length > best.Length) best = text;
                }
            stanzas.Add(best);
        }
        return stanzas;
    }

    private static string Words(Score sc, int s, int v, int verse)
    {
        var text = new StringBuilder();
        foreach (var m in sc.Measures)
            foreach (var e in m.Staves[s].Voice(v))
            {
                string syl = e.LyricAt(verse).Trim();
                if (syl.Length == 0 || syl == "_") continue;
                bool continues = syl.EndsWith('-');
                if (continues) syl = syl[..^1];
                syl = syl.Replace("_", "").Replace('‿', ' ');
                text.Append(syl);
                if (!continues) text.Append(' ');
            }
        return text.ToString().Trim();
    }
}
