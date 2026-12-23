using System.Text;

namespace Ripieno.Player.Engine.Recording;

/// <summary>
/// Writes a Standard MIDI File (format 1) by hand: track 0 carries tempo, time signature and the
/// stop changes as text events; one track per manual with its notes. Times in seconds become
/// ticks at the given tempo, so the file opens in any notation program at the right speed.
/// </summary>
public sealed class MidiFileBuilder
{
    private readonly List<byte[]> _tracks = new();

    public MidiFileBuilder(int ticksPerQuarter = 480)
    {
        if (ticksPerQuarter <= 0 || ticksPerQuarter > 32767) throw new ArgumentOutOfRangeException(nameof(ticksPerQuarter));
        TicksPerQuarter = ticksPerQuarter;
    }

    public int TicksPerQuarter { get; }
    public double Bpm { get; private set; } = 120;

    /// <summary>Track 0: tempo, time signature, an optional title, and the stop changes as text.</summary>
    public MidiFileBuilder AddTempoTrack(double bpm, int beats, int beatUnit, string? title = null, IEnumerable<StopEvent>? stops = null)
    {
        if (bpm <= 0) throw new ArgumentOutOfRangeException(nameof(bpm));
        Bpm = bpm;
        var events = new List<(long Tick, byte[] Bytes)>();
        if (!string.IsNullOrEmpty(title)) events.Add((0, Meta(0x03, Encoding.Latin1.GetBytes(title))));
        int microsPerQuarter = (int)Math.Round(60_000_000.0 / bpm);
        events.Add((0, Meta(0x51, [(byte)(microsPerQuarter >> 16), (byte)(microsPerQuarter >> 8), (byte)microsPerQuarter])));
        int denominatorPower = (int)Math.Round(Math.Log2(Math.Max(1, beatUnit)));
        events.Add((0, Meta(0x58, [(byte)Math.Max(1, beats), (byte)denominatorPower, 24, 8])));
        if (stops != null)
            foreach (var s in stops)
                events.Add((Ticks(s.Seconds), Meta(0x01, Encoding.Latin1.GetBytes($"Stop: {s.Name} {(s.On ? "ON" : "OFF")}"))));
        _tracks.Add(Track(events));
        return this;
    }

    /// <summary>One track of notes on a channel (1..16). Open notes are closed at <paramref name="endSeconds"/>.</summary>
    public MidiFileBuilder AddNoteTrack(string name, int channel, IEnumerable<NoteEvent> notes, double endSeconds, int velocity = 80)
    {
        if (channel is < 1 or > 16) throw new ArgumentOutOfRangeException(nameof(channel));
        byte ch = (byte)(channel - 1);
        var events = new List<(long Tick, byte[] Bytes)>();
        if (!string.IsNullOrEmpty(name)) events.Add((0, Meta(0x03, Encoding.Latin1.GetBytes(name))));
        foreach (var n in notes)
        {
            if (n.MidiNote is < 0 or > 127) continue;
            double off = n.IsOpen ? endSeconds : n.OffSeconds;
            if (off <= n.OnSeconds) off = n.OnSeconds + 60.0 / Bpm / 8; // at least a 32nd, so the note exists
            events.Add((Ticks(n.OnSeconds), [(byte)(0x90 | ch), (byte)n.MidiNote, (byte)Math.Clamp(velocity, 1, 127)]));
            events.Add((Ticks(off), [(byte)(0x80 | ch), (byte)n.MidiNote, 0]));
        }
        _tracks.Add(Track(events));
        return this;
    }

    public byte[] Build()
    {
        using var ms = new MemoryStream();
        ms.Write("MThd"u8);
        WriteInt32(ms, 6);
        WriteInt16(ms, 1);
        WriteInt16(ms, _tracks.Count);
        WriteInt16(ms, TicksPerQuarter);
        foreach (var t in _tracks) ms.Write(t);
        return ms.ToArray();
    }

    private long Ticks(double seconds) => (long)Math.Round(Math.Max(0, seconds) * Bpm / 60.0 * TicksPerQuarter);

    private static byte[] Meta(byte type, byte[] data)
    {
        var bytes = new List<byte> { 0xFF, type };
        bytes.AddRange(VarLen(data.Length));
        bytes.AddRange(data);
        return bytes.ToArray();
    }

    private static byte[] Track(List<(long Tick, byte[] Bytes)> events)
    {
        // Stable sort: note-offs stay before note-ons at the same tick only if added first; sort by tick, then by status (0x8x before 0x9x)
        var ordered = events.Select((e, i) => (e.Tick, Order: e.Bytes[0] >= 0x80 && e.Bytes[0] < 0xF0 ? (e.Bytes[0] & 0xF0) : 0, i, e.Bytes))
                            .OrderBy(e => e.Tick).ThenBy(e => e.Order).ThenBy(e => e.i).ToList();
        using var body = new MemoryStream();
        long last = 0;
        foreach (var e in ordered)
        {
            body.Write(VarLen(e.Tick - last));
            body.Write(e.Bytes);
            last = e.Tick;
        }
        body.Write([0x00, 0xFF, 0x2F, 0x00]); // end of track
        using var track = new MemoryStream();
        track.Write("MTrk"u8);
        WriteInt32(track, (int)body.Length);
        body.WriteTo(track);
        return track.ToArray();
    }

    /// <summary>MIDI variable-length quantity, 7 bits per byte, high bit = more follows.</summary>
    public static byte[] VarLen(long value)
    {
        if (value < 0) throw new ArgumentOutOfRangeException(nameof(value));
        var bytes = new List<byte> { (byte)(value & 0x7F) };
        value >>= 7;
        while (value > 0)
        {
            bytes.Insert(0, (byte)((value & 0x7F) | 0x80));
            value >>= 7;
        }
        return bytes.ToArray();
    }

    private static void WriteInt32(Stream s, int v) => s.Write([(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v]);
    private static void WriteInt16(Stream s, int v) => s.Write([(byte)(v >> 8), (byte)v]);
}
