using Ripieno.Player.Engine.Midi;

namespace Ripieno.Player.Tests;

public class MidiBindingTests
{
    [Fact]
    public void Same_channel_on_two_devices_reaches_only_the_bound_keyboard()
    {
        var pedal = new MidiBinding("USB2.0-MIDI", 1);
        var positive = new MidiBinding("USB Midi", 1);

        Assert.True(pedal.Matches("USB2.0-MIDI", 1));
        Assert.False(pedal.Matches("USB Midi", 1));
        Assert.True(positive.Matches("USB Midi", 1));
        Assert.False(positive.Matches("USB2.0-MIDI", 1));
    }

    [Fact]
    public void A_binding_without_device_listens_to_every_device()
    {
        var old = new MidiBinding(null, 3);
        Assert.True(old.Matches("anything", 3));
        Assert.False(old.Matches("anything", 4));
        Assert.False(MidiBinding.None.Matches("anything", 0));
    }

    [Fact]
    public void Device_names_are_compared_ignoring_case()
    {
        Assert.True(new MidiBinding("USB Midi", 2).Matches("usb midi", 2));
    }

    [Fact]
    public void Enclosure_binding_can_take_any_channel()
    {
        var swell = new EnclosureMidiBinding("USB Midi", 0, 7);
        Assert.True(swell.Matches("USB Midi", 5, 7));
        Assert.False(swell.Matches("USB Midi", 5, 11));
        Assert.False(swell.Matches("USB2.0-MIDI", 5, 7));
        Assert.True(new EnclosureMidiBinding("USB Midi", 2, 7).Matches("USB Midi", 2, 7));
        Assert.False(new EnclosureMidiBinding("USB Midi", 2, 7).Matches("USB Midi", 3, 7));
        Assert.False(EnclosureMidiBinding.None.Matches("USB Midi", 1, 0));
    }

    [Fact]
    public void Identical_product_names_get_a_number()
    {
        Assert.Equal(["USB Midi", "Other", "USB Midi (2)", "usb midi (3)"],
            MidiDeviceNames.MakeUnique(["USB Midi", "Other", "USB Midi", "usb midi"]));
    }

    [Fact]
    public void A_keyboard_back_under_another_name_stands_in_only_when_there_is_no_doubt()
    {
        // the Xeon on Linux, 28 Dec 2026: the same keyboard in another socket, another name, and Azzio stayed mute
        const string old = "USB Device 0x552d:0x4348:USB Device 0x552d:0x4348 MIDI 1", now = "USB Midi:USB Midi MIDI 1", pedals = "Pedaliera";
        Assert.Equal(now, MidiDeviceNames.StandIn(old, [old, old, pedals], [pedals, now]));
        Assert.Equal(now, MidiDeviceNames.StandIn(old, [old, null], [now]));
        // two devices free, or two missing: the user chooses
        Assert.Null(MidiDeviceNames.StandIn(old, [old, pedals], [pedals, now, "Altra tastiera"]));
        Assert.Null(MidiDeviceNames.StandIn(old, [old, pedals], [now]));
        // the port ALSA always lists on Linux is no keyboard
        Assert.Equal(now, MidiDeviceNames.StandIn(old, [old, pedals], [pedals, now, "Midi Through:Midi Through Port-0"]));
        // nothing free, and a device that is there needs no stand-in
        Assert.Null(MidiDeviceNames.StandIn(old, [old, pedals], [pedals]));
        Assert.Null(MidiDeviceNames.StandIn(pedals, [old, pedals], [pedals, now]));
    }

    [Fact]
    public void Bindings_survive_the_settings_file()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(new[] { new MidiBinding("USB Midi", 4), MidiBinding.None });
        var back = System.Text.Json.JsonSerializer.Deserialize<MidiBinding[]>(json)!;
        Assert.Equal(new MidiBinding("USB Midi", 4), back[0]);
        Assert.False(back[1].IsSet);
    }
}
