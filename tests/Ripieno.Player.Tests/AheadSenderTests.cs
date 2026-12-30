using Ripieno.Player.Engine.Samples;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Recording;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

/// <summary>27 Dec 2026: on the phone, whose card asks for big blocks, notes written equal came out one short and one long.</summary>
public class AheadSenderTests
{
    private const int Rate = 48000;

    private sealed class OnePipe(SoundEngine engine) : IMidiSongTarget
    {
        public void Note(int track, int channel, int note, int velocity) { if (velocity > 0) engine.PipeOn(0); else engine.PipeOff(0); }
        public void Controller(int track, int channel, int controller, int value) { }
        public void Stop(string name, bool on) { }
        public void ReleaseAll() => engine.PipeOff(0);
    }

    [Fact]
    public void Equal_notes_last_equal_whatever_the_block_and_however_late_the_sender()
    {
        var notes = Enumerable.Range(0, 12).Select(i => new NoteEvent(0, "Organo", 60, 0.1 + i * 0.137, 0.1 + i * 0.137 + 0.09)).ToArray();
        var song = MidiSong.Read(new MidiFileBuilder().AddTempoTrack(60, 4, 4, "Prova", []).AddNoteTrack("Organo", 1, notes, 2).Build());
        var sample = WavLoader.Decode(TestWav.Sine(440, 0.5, Rate, loops: [(1000, 20999)]));
        using var engine = new SoundEngine(Rate, 1024) { MixThreads = 1 };
        engine.SetOrgan(new OrganSound { Pipes = [new PipeSound { Attacks = [new AttackSection { Sample = sample }], MidiKey = 60 }], WindchestCount = 1, WindchestTremulants = [[]] });
        var player = new MidiSongPlayer(song);
        var sender = new AheadSender(engine, player, new OnePipe(engine));
        player.Play();

        var card = new float[2 * 960];   // 20 ms
        var random = new Random(3);
        for (int k = 0, asleep = 0; k < 120; k++)
        {
            if (asleep-- <= 0)
            {
                sender.Pump();
                asleep = random.Next(4);   // up to 60 ms late
            }
            engine.Render(card);
        }

        var times = engine.KeyTimes();
        Assert.Equal(24, times.Length);
        Assert.All(times, t => Assert.InRange(t.Taken - t.Due, 0, 240));
        for (int i = 0; i < 24; i += 2)
        {
            Assert.True(times[i].On && !times[i + 1].On);
            Assert.InRange((times[i + 1].Taken - times[i].Taken) * 1000.0 / Rate, 84, 96);
        }
    }
}
