using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Services;

namespace Ripieno.Player.Ui.Tests;

public class GlobalMidiTests
{
    [Fact]
    public void An_organ_without_its_own_choice_starts_from_the_shared_layout_of_its_keyboards()
    {
        var settings = new PlayerSettings();
        var mine = new[] { new MidiBinding("Studio", 3), new MidiBinding("Studio", 1), new MidiBinding("Studio", 2) };
        settings.GlobalManualMidi[PlayerSettings.GlobalKey(3, hasPedals: true)] = mine;

        var found = settings.ManualBindingsFor("any.organ", 3, hasPedals: true);

        Assert.Equal(mine, found);
    }

    [Fact]
    public void A_bigger_organ_takes_the_console_from_the_lowest_keyboard_up_and_leaves_the_rest_unconnected()
    {
        var settings = new PlayerSettings();
        settings.GlobalManualMidi[PlayerSettings.GlobalKey(3, hasPedals: true)] = [new("Studio", 3), new("Studio", 1), new("Studio", 2)];

        var bigger = settings.ManualBindingsFor("any.organ", 5, hasPedals: true);

        Assert.Equal([new("Studio", 3), new("Studio", 1), new("Studio", 2), MidiBinding.None, MidiBinding.None], bigger);
    }

    [Fact]
    public void A_smaller_organ_takes_the_pedalboard_and_the_lowest_keyboards_of_the_console()
    {
        var settings = new PlayerSettings();
        settings.GlobalManualMidi[PlayerSettings.GlobalKey(4, hasPedals: true)] = [new("Studio", 4), new("Studio", 1), new("Studio", 2), new("Studio", 3)];

        Assert.Equal([new("Studio", 4), new("Studio", 1), new("Studio", 2)], settings.ManualBindingsFor("any.organ", 3, hasPedals: true));
        // No pedalboard on the organ: the console's is left out, the keyboards still start from the lowest
        Assert.Equal([new("Studio", 1), new("Studio", 2)], settings.ManualBindingsFor("positive.organ", 2, hasPedals: false));
    }

    [Fact]
    public void An_organ_with_its_own_choice_keeps_it()
    {
        var settings = new PlayerSettings();
        settings.GlobalManualMidi[PlayerSettings.GlobalKey(2, hasPedals: false)] = [new("Studio", 1), new("Studio", 2)];
        settings.ManualMidi["mine.organ"] = [new("Piano", 5), new("Piano", 6)];

        var found = settings.ManualBindingsFor("mine.organ", 2, hasPedals: false);

        Assert.Equal("Piano", found[0].Device);
    }
}
