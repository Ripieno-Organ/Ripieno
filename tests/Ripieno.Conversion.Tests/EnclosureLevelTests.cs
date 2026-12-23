using Ripieno.Conversion.Steps;

namespace Ripieno.Conversion.Tests;

/// <summary>A converted swell box shuts by as much as Hauptwerk says, not by GrandOrgue's default 1 % (-40 dB).</summary>
public class EnclosureLevelTests
{
    [Fact]
    public void Dortmund_shuts_by_6_dB()
    {
        // Dortmund surround: every EnclosurePipe has FiltParamWhenClsd_OverallAttnDb = 6
        Assert.Equal(50, BuildEnclosuresStep.MinimumLevel([6, 6, 6]));
    }

    [Fact]
    public void Litomysl_takes_the_median_of_its_pipes()
    {
        // Litomysl v2: 7 .. 9 dB along the compass
        Assert.Equal(40, BuildEnclosuresStep.MinimumLevel([9, 8.7, 8.3, 8, 7.7, 7.3, 7]));
    }

    [Fact]
    public void Without_a_word_from_Hauptwerk_it_stays_as_before()
    {
        Assert.Equal(1, BuildEnclosuresStep.MinimumLevel([]));
    }

    [Fact]
    public void The_level_stays_between_1_and_100_percent()
    {
        Assert.Equal(1, BuildEnclosuresStep.MinimumLevel([80]));
        Assert.Equal(100, BuildEnclosuresStep.MinimumLevel([-3]));
    }
}
