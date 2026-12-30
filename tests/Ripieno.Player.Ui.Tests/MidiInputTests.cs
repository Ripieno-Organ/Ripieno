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
    public void On_Linux_a_keyboard_plugged_in_again_keeps_its_name()
    {
        if (!OperatingSystem.IsLinux()) return;
        Assert.Equal(RtMidiIn.StableName("Tastiera:Tastiera MIDI 1 24:0"), RtMidiIn.StableName("Tastiera:Tastiera MIDI 1 28:0"));
        Assert.Equal("Tastiera:Tastiera MIDI 1", RtMidiIn.StableName("Tastiera:Tastiera MIDI 1 24:0"));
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

    /// <summary>«Una tastiera sola»: the one keyboard on the Great, the pedalboard with nothing that plays it.</summary>
    private static (MidiInput Midi, OrganController Organ, BlockingCollection<MidiMessage> Heard) OneKeyboardPlaying(OneKeyboard help)
    {
        var organ = new OrganController(TestSupport.TestOrgan(), new TestSupport.Silent());
        var midi = new MidiInput();
        var heard = new BlockingCollection<MidiMessage>();
        midi.Received += heard.Add;
        midi.NameSlots("Tastiera");
        MidiBinding[] bindings = [MidiBinding.None, new MidiBinding("Tastiera", 1), MidiBinding.None];
        midi.Route(organ, bindings, 0, help.On(OneKeyboard.Keyboards(bindings, organ.ConsoleManualIndexes, hasPedals: true)));
        return (midi, organ, heard);
    }

    private static void Press(MidiInput midi, BlockingCollection<MidiMessage> heard, int note)
    {
        midi.Feed(0, Raw(NoteOnChannel1, note, 100));
        Next(heard);
    }

    private static void Lift(MidiInput midi, BlockingCollection<MidiMessage> heard, int note)
    {
        midi.Feed(0, Raw(NoteOffChannel1, note, 0));
        Next(heard);
    }

    [Fact]
    public void One_keyboard_the_bass_of_the_left_hand_plays_the_pedalboard_and_stays_until_every_key_is_up()
    {
        var (midi, organ, heard) = OneKeyboardPlaying(new OneKeyboard { Bass = true });
        using (midi)
        {
            Press(midi, heard, 48);
            Press(midi, heard, 55);
            Press(midi, heard, 72);
            Assert.True(Down(organ, 1, 48) && Down(organ, 1, 55) && Down(organ, 1, 72));
            Assert.True(Down(organ, 0, 48));
            Assert.False(Down(organ, 0, 55));

            Lift(midi, heard, 48);
            Assert.False(Down(organ, 1, 48));
            Assert.True(Down(organ, 0, 48));   // the feet hold the bass while a key is down

            Lift(midi, heard, 55);
            Lift(midi, heard, 72);
            Assert.False(Down(organ, 0, 48));
        }
    }

    [Fact]
    public void One_keyboard_the_melody_also_plays_the_manual_above_or_the_right_hand_plays_it_instead()
    {
        var (midi, organ, heard) = OneKeyboardPlaying(new OneKeyboard { Right = RightHand.Melody });
        using (midi)
        {
            Press(midi, heard, 64);
            Press(midi, heard, 72);
            Assert.True(Down(organ, 1, 64) && Down(organ, 1, 72));
            Assert.True(Down(organ, 2, 72));
            Assert.False(Down(organ, 2, 64));
            Assert.False(Down(organ, 0, 64));   // no bass asked

            // the split chosen while the keys are down: they are let go, then the right hand is on the Swell alone
            MidiBinding[] bindings = [MidiBinding.None, new MidiBinding("Tastiera", 1), MidiBinding.None];
            midi.Route(organ, bindings, 0, new OneKeyboard { Right = RightHand.Split }.On(OneKeyboard.Keyboards(bindings, organ.ConsoleManualIndexes, hasPedals: true)));
            Assert.False(Down(organ, 1, 64) || Down(organ, 1, 72) || Down(organ, 2, 72));
            Lift(midi, heard, 64);
            Lift(midi, heard, 72);
            Press(midi, heard, 48);
            Press(midi, heard, 72);
            Assert.True(Down(organ, 1, 48));
            Assert.True(Down(organ, 2, 72));
            Assert.False(Down(organ, 1, 72));
        }
    }

    [Fact]
    public void The_session_tells_the_router_the_helps_chosen_and_takes_them_away_again()
    {
        var organ = new OrganController(TestSupport.TestOrgan(), new TestSupport.Silent());
        using var session = TestSupport.Session(organ);
        session.Settings.TransposeSemitones = 0;   // in memory only: the test never saves
        // the one keyboard of the organist on the Great, as the organ's page would have it
        typeof(OrganSession).GetField("_manualMidi", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .SetValue(session, new[] { MidiBinding.None, new MidiBinding(null, 1), MidiBinding.None });
        Assert.Equal(new OneKeyboard.Manuals(Hands: 1, Feet: 0, Other: 2), session.OneKeyboardManuals);
        Assert.False(session.OneKeyboardOn);

        session.SetOneKeyboard(new OneKeyboard { Bass = true, Right = RightHand.Melody });
        Assert.True(session.OneKeyboardOn);
        session.Midi.Feed(0, Raw(NoteOnChannel1, 48, 100));
        session.Midi.Feed(0, Raw(NoteOnChannel1, 72, 100));
        Assert.True(Down(organ, 1, 48) && Down(organ, 1, 72));
        Assert.True(Down(organ, 0, 48), "the bass on the pedalboard");
        Assert.True(Down(organ, 2, 72), "the melody on the Swell");

        // turned off with the keys down: what the helps added goes, and the keyboard plays the Great alone
        session.SetOneKeyboard(new OneKeyboard());
        Assert.False(session.OneKeyboardOn);
        Assert.False(Down(organ, 0, 48) || Down(organ, 2, 72));
        session.Midi.Feed(0, Raw(NoteOffChannel1, 48, 0));
        session.Midi.Feed(0, Raw(NoteOffChannel1, 72, 0));
        session.Midi.Feed(0, Raw(NoteOnChannel1, 48, 100));
        Assert.True(Down(organ, 1, 48));
        Assert.False(Down(organ, 0, 48));
    }

    [Fact]
    public void Without_helps_the_one_keyboard_plays_its_manual_alone()
    {
        var (midi, organ, heard) = OneKeyboardPlaying(new OneKeyboard());
        using (midi)
        {
            Press(midi, heard, 48);
            Assert.True(Down(organ, 1, 48));
            Assert.False(Down(organ, 0, 48));
            Assert.False(Down(organ, 2, 48));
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
