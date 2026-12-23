using Ripieno.Core.Models.Hw;
using Xunit;

namespace Ripieno.Core.Tests;

/// <summary>
/// SP Modern and another organ by the same author, re-saved in 2025, gave a base pitch that turned
/// into [Organ] PitchTuning=-Infinity, and GrandOrgue refused to load them.
/// </summary>
public class HwBasePitchTests
{
    private static HwObjectGraph GraphWith(string? attr, string? value)
    {
        var graph = new HwObjectGraph();
        var general = new HwObject("_General", 1);
        if (attr != null) general.SetAttribute(attr, value!);
        graph.Add(general);
        return graph;
    }

    [Theory]
    [InlineData("AudioEngine_BasePitchHz", "0")]
    [InlineData("n1", "0")]
    [InlineData("AudioEngine_BasePitchHz", "-4.4e+2")]
    [InlineData("AudioEngine_BasePitchHz", "3e+3")]
    [InlineData("AudioEngine_BasePitchHz", "")]
    [InlineData(null, null)]
    public void UnusableBasePitch_FallsBackTo440(string? attr, string? value)
    {
        Assert.Equal(440.0, GraphWith(attr, value).BasePitchHz);
    }

    [Theory]
    [InlineData("AudioEngine_BasePitchHz", "4.15e+2", 415.0)]
    [InlineData("n1", "4.66e+2", 466.0)]
    public void RealBasePitch_IsKept(string attr, string value, double expected)
    {
        Assert.Equal(expected, GraphWith(attr, value).BasePitchHz, 3);
    }
}
