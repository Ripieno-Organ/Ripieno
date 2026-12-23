using Ripieno.Core.Building;
using Xunit;

namespace Ripieno.Core.Tests;

/// <summary>
/// What the names of a sample folder say: note of a file (GrandOrgue/Jeux style, 036 = C2 = MIDI 36),
/// release markers, footage of a rank folder.
/// </summary>
public class SampleNamingTests
{
    [Theory]
    [InlineData("036-c", 36)]
    [InlineData("036", 36)]
    [InlineData("36 C", 36)]
    [InlineData("060-C#", 60)]
    [InlineData("C2", 36)]
    [InlineData("c#3", 49)]
    [InlineData("Fis3", 54)]
    [InlineData("Bb2", 46)]
    [InlineData("Es3", 51)]
    [InlineData("H2", 47)]
    [InlineData("B2", 47)]
    [InlineData("Do3", 48)]
    [InlineData("Sol#2", 44)]
    [InlineData("C-1", 0)]
    [InlineData("pipe036", 36)]
    [InlineData("Pipe_072", 72)]
    [InlineData("Principale_060", 60)]
    public void ParseMidiNote_ReadsTheCommonConventions(string stem, int expected)
    {
        Assert.Equal(expected, SampleNaming.ParseMidiNote(stem));
    }

    [Theory]
    [InlineData("sample")]
    [InlineData("Bourdon")]
    [InlineData("200")]
    public void ParseMidiNote_NullWhenTheNameHasNoNote(string stem)
    {
        Assert.Null(SampleNaming.ParseMidiNote(stem));
    }

    [Theory]
    [InlineData("036-c-rel", "036-c")]
    [InlineData("036_release", "036")]
    [InlineData("036 rel", "036")]
    [InlineData("rel036", "036")]
    [InlineData("rel_036-c", "036-c")]
    [InlineData("036-r", "036")]
    [InlineData("036r", "036")]
    public void ReleaseMarker_IsRecognisedAndRemoved(string stem, string bare)
    {
        Assert.True(SampleNaming.TryStripReleaseMarker(stem, out string rest));
        Assert.Equal(bare, rest);
    }

    [Theory]
    [InlineData("036-c")]
    [InlineData("Fis3")]
    [InlineData("Tiercer")]
    [InlineData("pipe036")]
    public void ReleaseMarker_NotFoundInAttackNames(string stem)
    {
        Assert.False(SampleNaming.TryStripReleaseMarker(stem, out _));
    }

    [Theory]
    [InlineData("Principale 8'", 8.0, "8'", "Principale")]
    [InlineData("Nasardo 2 2/3", 8.0 / 3, "2 2/3'", "Nasardo")]
    [InlineData("Terza 1 3/5'", 1.6, "1 3/5'", "Terza")]
    [InlineData("Bordone 16ft", 16.0, "16'", "Bordone")]
    [InlineData("Flauto 4", 4.0, "4'", "Flauto")]
    [InlineData("Voce_umana_8", 8.0, "8'", "Voce umana")]
    [InlineData("Ottava 4’", 4.0, "4'", "Ottava")]
    [InlineData("Nasardo 2-2-3", 8.0 / 3, "2 2/3'", "Nasardo")]   // no slash in a Windows folder name
    [InlineData("Terza 1_3_5", 1.6, "1 3/5'", "Terza")]
    [InlineData("Decimanona 1 1-3'", 4.0 / 3, "1 1/3'", "Decimanona")]
    public void Footage_IsReadFromTheFolderName(string folder, double feet, string text, string name)
    {
        Assert.True(SampleNaming.TryParseFootage(folder, out double f, out string t, out string rest));
        Assert.Equal(feet, f, 6);
        Assert.Equal(text, t);
        Assert.Equal(name, SampleNaming.CleanName(rest));
    }

    [Theory]
    [InlineData("Mixture IV")]
    [InlineData("Tremolo")]
    [InlineData("Rank 036")]
    public void Footage_AbsentWhenNotStated(string folder)
    {
        Assert.False(SampleNaming.TryParseFootage(folder, out _, out _, out _));
    }

    [Theory]
    [InlineData(8.0, 8)]
    [InlineData(4.0, 16)]
    [InlineData(16.0, 4)]
    [InlineData(32.0, 2)]
    [InlineData(8.0 / 3, 24)]
    [InlineData(1.6, 40)]
    [InlineData(4.0 / 3, 48)]
    public void HarmonicNumber_Is64OverFootage(double feet, int harmonic)
    {
        Assert.Equal(harmonic, SampleNaming.HarmonicNumberFromFootage(feet));
    }
}
