using Ripieno.Player.Engine.Midi;
using Xunit;

namespace Ripieno.Player.Tests;

/// <summary>
/// «Una tastiera sola» (25 Dec 2026): which manuals the helps mean on an organ and what the router is told. What the
/// router then plays is tested in the engine (midi.rs) and through the real router in MidiInputTests.
/// </summary>
public sealed class OneKeyboardTests
{
    private static readonly MidiBinding Keyboard = new("Tastiera", 1);

    [Fact]
    public void TheHandsPlayTheLowestManualThatListensToAKeyboardAndTheOtherIsTheNextOneUp()
    {
        // pedal, Great, Swell, Choir: the one keyboard is on the Swell
        var manuals = OneKeyboard.Keyboards([MidiBinding.None, MidiBinding.None, Keyboard, MidiBinding.None], [0, 1, 2, 3], hasPedals: true);
        Assert.Equal(new OneKeyboard.Manuals(Hands: 2, Feet: 0, Other: 3), manuals);
    }

    [Fact]
    public void WithNoKeyboardConnectedTheHandsAreTheLowestManualOfTheConsole()
    {
        var manuals = OneKeyboard.Keyboards([MidiBinding.None, MidiBinding.None, MidiBinding.None], [0, 1, 2], hasPedals: true);
        Assert.Equal(new OneKeyboard.Manuals(Hands: 1, Feet: 0, Other: 2), manuals);
    }

    [Fact]
    public void OnlyTheKeyboardsOfTheConsoleCountAndAnOrganWithoutPedalsHasNoFeet()
    {
        // helper manuals of the file (3 and 4) are not keyboards of the console
        var withHelpers = OneKeyboard.Keyboards([MidiBinding.None, Keyboard, MidiBinding.None, MidiBinding.None, MidiBinding.None], [0, 1], hasPedals: true);
        Assert.Equal(new OneKeyboard.Manuals(Hands: 1, Feet: 0, Other: -1), withHelpers);

        var noPedals = OneKeyboard.Keyboards([Keyboard, MidiBinding.None], [0, 1], hasPedals: false);
        Assert.Equal(new OneKeyboard.Manuals(Hands: 0, Feet: -1, Other: 1), noPedals);
    }

    [Fact]
    public void NothingChosenIsNoHelpAndDefaultIsNotNone()
    {
        var all = new OneKeyboard.Manuals(1, 0, 2);
        Assert.Equal(MidiHelps.None, new OneKeyboard().On(all));
        Assert.True(MidiHelps.None.From < 0);
        Assert.Equal(OneKeyboard.DefaultPoint, new OneKeyboard().Point);
    }

    [Fact]
    public void EachChoiceTellsTheRouterItsManual()
    {
        var all = new OneKeyboard.Manuals(Hands: 1, Feet: 0, Other: 2);
        Assert.Equal(new MidiHelps { From = 1, Point = 60, BassTo = 0, MelodyTo = -1, Upper = -1 }, new OneKeyboard { Bass = true }.On(all));
        Assert.Equal(new MidiHelps { From = 1, Point = 55, BassTo = -1, MelodyTo = 2, Upper = -1 }, new OneKeyboard { Right = RightHand.Melody, Point = 55 }.On(all));
        Assert.Equal(new MidiHelps { From = 1, Point = 60, BassTo = 0, MelodyTo = -1, Upper = 2 }, new OneKeyboard { Bass = true, Right = RightHand.Split }.On(all));
    }

    [Fact]
    public void AHelpTheOrganCannotDoIsOff()
    {
        // one manual and a pedalboard: no melody, no split; the bass stays
        var small = new OneKeyboard.Manuals(Hands: 1, Feet: 0, Other: -1);
        Assert.Equal(new MidiHelps { From = 1, Point = 60, BassTo = 0, MelodyTo = -1, Upper = -1 }, new OneKeyboard { Bass = true, Right = RightHand.Split }.On(small));
        Assert.Equal(MidiHelps.None, new OneKeyboard { Right = RightHand.Melody }.On(small));
        // no pedalboard: no bass
        Assert.Equal(MidiHelps.None, new OneKeyboard { Bass = true }.On(new OneKeyboard.Manuals(Hands: 0, Feet: -1, Other: 1)));
    }

    [Fact]
    public void ThePointStaysInsideTheKeyboard()
    {
        var all = new OneKeyboard.Manuals(1, 0, 2);
        Assert.Equal(OneKeyboard.LowestPoint, new OneKeyboard { Bass = true, Point = 0 }.On(all).Point);
        Assert.Equal(OneKeyboard.HighestPoint, new OneKeyboard { Bass = true, Point = 127 }.On(all).Point);
    }

    [Fact]
    public void TheChoiceIsKeptAsItIsInTheSettingsFile()
    {
        var kept = new OneKeyboard { Bass = true, Right = RightHand.Split, Point = 57 };
        string json = System.Text.Json.JsonSerializer.Serialize(kept);
        Assert.Equal(kept, System.Text.Json.JsonSerializer.Deserialize<OneKeyboard>(json));
        // a settings file written before the helps existed: all off
        Assert.Equal(new OneKeyboard(), System.Text.Json.JsonSerializer.Deserialize<OneKeyboard>("{}"));
    }
}
