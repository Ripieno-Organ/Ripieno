using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

public class SoundEnrichmentTests
{
    private static SampleSetAnalysis Set(double reverbSeconds, int releases = 64) =>
        new(64, 0.5, releases, reverbSeconds, 0);

    private static BundledRoom Room(string file, string category, double rt60) =>
        new(file, file, file, category, rt60, "CC BY 4.0", "", "", "", 1, "");

    private static readonly BundledRoom[] Catalogue =
    [
        Room("chiesetta.wav", "small church", 1.3),
        Room("patrington.wav", "large church", 1.7),
        Room("york.wav", "cathedral", 7.2),
        Room("st-george.wav", "medium church", 2.8),
        Room("sala.wav", "concert hall", 2.0),
    ];

    [Fact]
    public void DrySetGetsTheChurchClosestToAParishChurch()
    {
        var choice = SoundEnrichment.ChooseReverb(Set(0.4), Catalogue);
        Assert.NotNull(choice);
        Assert.Equal("Bundled:patrington.wav", choice.Room);
        Assert.Equal(SoundEnrichment.DryWetDb, choice.WetDb);
    }

    [Theory]
    [InlineData(1.2)]   // already some room
    [InlineData(3.0)]   // recorded in a big church
    public void SetWithItsOwnRoomGetsNoReverb(double reverbSeconds) =>
        Assert.Null(SoundEnrichment.ChooseReverb(Set(reverbSeconds), Catalogue));

    [Fact]
    public void UnmeasuredSetGetsNoReverb()
    {
        Assert.Null(SoundEnrichment.ChooseReverb(null, Catalogue));
        Assert.Null(SoundEnrichment.ChooseReverb(Set(0, releases: 0), Catalogue));
    }

    [Fact]
    public void WithoutBundledChurchesTheSyntheticOneIsUsed()
    {
        var choice = SoundEnrichment.ChooseReverb(Set(0.4), [Room("york.wav", "cathedral", 7.2)]);
        Assert.Equal("Chiesa", choice?.Room);
    }

    [Fact]
    public void SimulatedStereoIsAlwaysOn() =>
        Assert.Equal(SoundEnrichment.MonoStereoWidth, SoundEnrichment.ChooseStereoWidth());
}
