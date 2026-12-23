using Ripieno.Player.Engine.Model;
using Ripieno.Player.Views;
using Xunit;

namespace Ripieno.Player.Ui.Tests;

/// <summary>
/// What the RAM bar and the registration bar show, shared by the WPF and the Avalonia bars (RamFigures, MemoryBarState,
/// MemoryBarText): read once, drawn by both.
/// </summary>
public class BarFiguresTests
{
    private const long Gb = 1L << 30;

    [Fact]
    public void TheRamBarIsWhatTheOthersLeaveAndTheOrganFillsIt()
    {
        var f = RamFigures.Of(16 * Gb, 6 * Gb, 4 * Gb, 9 * Gb)!.Value;
        Assert.Equal(10 * Gb, f.Usable);
        Assert.Equal(4 * Gb, f.Organ);
        Assert.False(f.Over);
    }

    [Fact]
    public void AnOrganBeyondTheLimitIsRedAndNeverOverflowsTheBar()
    {
        var f = RamFigures.Of(16 * Gb, 6 * Gb, 12 * Gb, 9 * Gb)!.Value;
        Assert.True(f.Over);
        Assert.Equal(f.Usable, f.Organ);
        Assert.Null(RamFigures.Of(0, 0, 0, 0));
    }

    [Fact]
    public void ACombinationFileOfAnotherOrganIsAskedAboutTheSameOneIsNot()
    {
        Assert.Null(MemoryBarText.OtherOrgan(" pibrac ", "Pibrac"));
        Assert.Null(MemoryBarText.OtherOrgan(null, "Pibrac"));
        Assert.NotNull(MemoryBarText.OtherOrgan("Litomysl", "Pibrac"));
        Assert.EndsWith(".cmb", MemoryBarText.SaveName(@"C:\Organi\Pibrac.organ"));
    }

    [Fact]
    public void TheRegistrationBarReadsTheOrgansState()
    {
        var organ = new OrganController(TestSupport.TestOrgan(), new TestSupport.Silent());
        var before = MemoryBarState.Read(organ);
        Assert.False(before.Set);
        organ.SetMode = true;
        organ.Tutti = true;
        var after = MemoryBarState.Read(organ);
        Assert.True(after.Set);
        Assert.True(after.Tutti);
        Assert.Equal(MemoryBarState.MemoryButtons, after.Lit.Length);
    }

    [Fact]
    public void TheMetronomesMenusGoIntoItsOptions()
    {
        var o = new Ripieno.Player.Services.MetronomeOptions();
        MetronomeChoices.Apply(o, "6/8", "Triplets", "Bell", "2");
        Assert.Equal((6, 8, 3), (o.BeatsPerBar, o.BeatUnit, o.SecondaryAccentEvery));
        Assert.Equal(Ripieno.Player.Engine.Sound.MetronomeSubdivision.Triplets, o.Subdivision);
        Assert.Equal(("6/8", "Triplets", "Bell", "2"), MetronomeChoices.TagsOf(o));
        MetronomeChoices.Apply(o, "4/4", "?", "?", "?");
        Assert.Equal((4, 0, Ripieno.Player.Engine.Sound.MetronomeSound.Bell), (o.BeatsPerBar, o.SecondaryAccentEvery, o.Sound));
        Assert.Equal(300, MetronomeChoices.Bpm(512.4));
        Assert.Equal(72, MetronomeChoices.Bpm(71.6));
        Assert.All(new[] { MetronomeChoices.Metres, MetronomeChoices.Subdivisions, MetronomeChoices.Sounds, MetronomeChoices.CountIns },
            menu => Assert.Contains(menu, item => item.Tag == menu[0].Tag));
    }
}
