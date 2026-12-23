using System.Collections.Concurrent;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Services;
using Xunit;

namespace Ripieno.Player.Ui.Tests;

/// <summary>
/// The MIDI input on the native router (10 Dec 2026): messages are fed as a device would send them, no device needed.
/// The test organ has pedal, Great and Swell (manuals 0, 1, 2).
/// </summary>
public class MidiInputTests
{
    private const int NoteOnChannel1 = 0x90, NoteOffChannel1 = 0x80;

    private static int Raw(int status, int note, int velocity) => status | note << 8 | velocity << 16;

    private static (MidiInput Midi, OrganController Organ, BlockingCollection<MidiMessage> Heard) Playing(int transpose = 0)
    {
        var organ = new OrganController(TestSupport.TestOrgan(), new TestSupport.Silent());
        var midi = new MidiInput();
        var heard = new BlockingCollection<MidiMessage>();
        midi.Received += heard.Add;
        midi.NameSlots("Pedaliera", "Tastiera");
        midi.Route(organ, [new MidiBinding("Pedaliera", 1), new MidiBinding("tastiera", 1), MidiBinding.None], transpose);
        return (midi, organ, heard);
    }

    private static bool Down(OrganController organ, int manual, int note) =>
        organ.Manuals[manual].IsKeyDown(note - organ.Manuals[manual].FirstLogicalKeyMidiNote);

    private static MidiMessage Next(BlockingCollection<MidiMessage> heard)
    {
        Assert.True(heard.TryTake(out var m, 5000), "no message arrived");
        return m;
    }

    [Fact]
    public void A_note_is_played_by_the_router_on_the_manual_of_its_device_and_told_afterwards()
    {
        var (midi, organ, heard) = Playing();
        using (midi)
        {
            midi.Feed(1, Raw(NoteOnChannel1, 60, 100));
            var on = Next(heard);
            Assert.Equal(new MidiMessage(MidiKind.NoteOn, 1, 60, 100, "Tastiera", Played: true), on);
            Assert.True(Down(organ, 1, 60));
            Assert.False(Down(organ, 0, 60));   // same channel, the other device

            midi.Feed(1, Raw(NoteOffChannel1, 60, 0));
            Assert.Equal(MidiKind.NoteOff, Next(heard).Kind);
            Assert.False(Down(organ, 1, 60));
        }
    }

    [Fact]
    public void The_transposer_given_with_the_route_moves_the_key()
    {
        var (midi, organ, heard) = Playing(transpose: 2);
        using (midi)
        {
            midi.Feed(1, Raw(NoteOnChannel1, 60, 100));
            Next(heard);
            Assert.True(Down(organ, 1, 62));
            Assert.False(Down(organ, 1, 60));
        }
    }

    [Fact]
    public void While_held_a_note_waits_for_the_listener_and_sounds_only_when_played()
    {
        var (midi, organ, heard) = Playing();
        using (midi)
        {
            midi.Hold(true);
            midi.Feed(1, Raw(NoteOnChannel1, 60, 100));
            var m = Next(heard);
            Assert.False(m.Played);
            Assert.False(Down(organ, 1, 60));

            midi.Play(m);
            Assert.True(Down(organ, 1, 60));
        }
    }

    [Fact]
    public void A_controller_is_told_and_not_played_and_no_organ_means_no_key()
    {
        var (midi, organ, heard) = Playing();
        using (midi)
        {
            midi.Feed(0, 0xB0 | 7 << 8 | 90 << 16);
            Assert.Equal(new MidiMessage(MidiKind.Controller, 1, 7, 90, "Pedaliera"), Next(heard));

            midi.Route(null, [], 0);
            midi.Feed(1, Raw(NoteOnChannel1, 60, 100));
            Next(heard);
            Assert.False(Down(organ, 1, 60));
        }
    }
}
