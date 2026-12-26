using Ripieno.Player.Engine.Midi;
using Xunit;

namespace Ripieno.Player.Tests;

/// <summary>Keyboards of the same model on one hub (24 Dec 2026): each finds its place again.</summary>
public sealed class MidiPlacesTests
{
    private static string[] Keys(MidiPlaces p) => p.Slots.Select(p.KeyOf).ToArray();

    [Fact]
    public void ByTheirSerialTheyAreToldApartWhateverTheOrder()
    {
        var today = new MidiPlaces();
        string first = today.KeyOf(today.Plug(1, "Digital Piano", "AA0001")), second = today.KeyOf(today.Plug(2, "Digital Piano", "AA0002"));
        Assert.NotEqual(first, second);
        var tomorrow = new MidiPlaces();
        Assert.Equal(second, tomorrow.KeyOf(tomorrow.Plug(7, "Digital Piano", "AA0002")));
        Assert.Equal(first, tomorrow.KeyOf(tomorrow.Plug(8, "Digital Piano", "AA0001")));
        Assert.False(tomorrow.Twins);
        Assert.Equal("Digital Piano …0002", tomorrow.TextOf(0));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    [InlineData("000000000001")]   // the same in every piece made
    public void WithoutACodeOfItsOwnTheOrderCounts(string? serial)
    {
        var p = new MidiPlaces();
        int first = p.Plug(1, "Digital Piano", serial), second = p.Plug(2, "Digital Piano", serial);
        Assert.NotEqual(first, second);
        Assert.Equal(p.KeyOf(first) + " (2)", p.KeyOf(second));
        Assert.True(p.Twins);
    }

    [Fact]
    public void OneTakenOutAndPutBackFindsItsOwnPlace()
    {
        var p = new MidiPlaces();
        int first = p.Plug(1, "Digital Piano", null), second = p.Plug(2, "Digital Piano", null);
        Assert.Equal(first, p.Unplug(1));
        Assert.Equal(["Digital Piano (2)"], Keys(p));
        Assert.Equal(first, p.Plug(3, "Digital Piano", null));
        Assert.Equal(second, p.Unplug(2));
        Assert.Equal(second, p.Plug(4, "Digital Piano", null));
        Assert.Equal(-1, p.Unplug(99));
    }

    [Fact]
    public void DifferentModelsKeepTheirPlainNames()
    {
        var p = new MidiPlaces();
        p.Plug(1, "Digital Piano", "AA0001");
        p.Plug(2, "Pedaliera", null);
        Assert.Equal(["Digital Piano", "Pedaliera"], p.Slots.Select(p.TextOf));
    }
}
