using System.Text;
using Ripieno.Player.Engine.Recording;

namespace Ripieno.Player.Tests;

public class MidiFileBuilderTests
{
    [Fact]
    public void Variable_length_quantities_follow_the_MIDI_spec()
    {
        Assert.Equal(new byte[] { 0x00 }, MidiFileBuilder.VarLen(0));
        Assert.Equal(new byte[] { 0x7F }, MidiFileBuilder.VarLen(127));
        Assert.Equal(new byte[] { 0x81, 0x00 }, MidiFileBuilder.VarLen(128));
        Assert.Equal(new byte[] { 0xFF, 0x7F }, MidiFileBuilder.VarLen(16383));
        Assert.Equal(new byte[] { 0x81, 0x80, 0x00 }, MidiFileBuilder.VarLen(16384));
    }

    [Fact]
    public void A_recording_becomes_a_format_1_file_with_tempo_track_and_one_track_per_manual()
    {
        var notes = new[]
        {
            new NoteEvent(0, "Great", 60, 0.0, 0.5),      // a quarter at 120 bpm
            new NoteEvent(0, "Great", 64, 0.5, 1.0),
            new NoteEvent(1, "Pedal", 36, 0.0, -1),       // still held when the recording stops
        };
        var stops = new[] { new StopEvent("Principal 8'", true, 0.0) };
        var bytes = new MidiFileBuilder(480)
            .AddTempoTrack(120, 3, 4, "Test", stops)
            .AddNoteTrack("Great", 1, notes.Where(n => n.Manual == 0), endSeconds: 2.0)
            .AddNoteTrack("Pedal", 2, notes.Where(n => n.Manual == 1), endSeconds: 2.0)
            .Build();

        var file = Parse(bytes);
        Assert.Equal(1, file.Format);
        Assert.Equal(3, file.Tracks.Count);
        Assert.Equal(480, file.Ppq);

        var tempo = file.Tracks[0];
        Assert.Contains(tempo, e => e.Status == 0xFF && e.Meta == 0x51 && e.Data.Length == 3 && ToInt(e.Data) == 500_000);
        Assert.Contains(tempo, e => e.Status == 0xFF && e.Meta == 0x58 && e.Data[0] == 3 && e.Data[1] == 2);
        Assert.Contains(tempo, e => e.Status == 0xFF && e.Meta == 0x01 && Encoding.Latin1.GetString(e.Data) == "Stop: Principal 8' ON");

        var great = file.Tracks[1];
        Assert.Contains(great, e => e.Meta == 0x03 && Encoding.Latin1.GetString(e.Data) == "Great");
        var ons = great.Where(e => e.Status == 0x90).ToList();
        Assert.Equal(2, ons.Count);
        Assert.Equal((0, 60), (ons[0].Tick, (int)ons[0].Data[0]));
        Assert.Equal((480, 64), (ons[1].Tick, (int)ons[1].Data[0]));
        Assert.Contains(great, e => e.Status == 0x80 && e.Data[0] == 60 && e.Tick == 480);

        var pedal = file.Tracks[2];
        Assert.Contains(pedal, e => e.Status == 0x91 && e.Data[0] == 36 && e.Tick == 0);
        Assert.Contains(pedal, e => e.Status == 0x81 && e.Data[0] == 36 && e.Tick == 1920); // closed at the end, 2 s
        Assert.All(file.Tracks, t => Assert.Equal(0x2F, t[^1].Meta));
    }

    // ---- a small SMF reader, enough to check what the builder wrote

    private sealed record Event(long Tick, int Status, int Meta, byte[] Data);
    private sealed record Smf(int Format, int Ppq, List<List<Event>> Tracks);

    private static int ToInt(byte[] d) => (d[0] << 16) | (d[1] << 8) | d[2];

    private static Smf Parse(byte[] b)
    {
        int p = 0;
        Assert.Equal("MThd", Encoding.ASCII.GetString(b, 0, 4));
        p = 8;
        int format = (b[p] << 8) | b[p + 1];
        int count = (b[p + 2] << 8) | b[p + 3];
        int ppq = (b[p + 4] << 8) | b[p + 5];
        p += 6;
        var tracks = new List<List<Event>>();
        for (int t = 0; t < count; t++)
        {
            Assert.Equal("MTrk", Encoding.ASCII.GetString(b, p, 4));
            int length = (b[p + 4] << 24) | (b[p + 5] << 16) | (b[p + 6] << 8) | b[p + 7];
            p += 8;
            int end = p + length;
            var events = new List<Event>();
            long tick = 0;
            while (p < end)
            {
                long delta = 0;
                byte v;
                do { v = b[p++]; delta = (delta << 7) | (uint)(v & 0x7F); } while ((v & 0x80) != 0);
                tick += delta;
                int status = b[p++];
                if (status == 0xFF)
                {
                    int meta = b[p++];
                    int len = b[p++];
                    events.Add(new Event(tick, status, meta, b[p..(p + len)]));
                    p += len;
                }
                else
                {
                    events.Add(new Event(tick, status, -1, b[p..(p + 2)]));
                    p += 2;
                }
            }
            tracks.Add(events);
        }
        return new Smf(format, ppq, tracks);
    }
}
