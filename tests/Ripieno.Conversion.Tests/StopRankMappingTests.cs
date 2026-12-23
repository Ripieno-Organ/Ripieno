using Ripieno.Core.Models.Go;
using Ripieno.Core.Parsing.Hw;
using Ripieno.Conversion.Pipeline;

namespace Ripieno.Conversion.Tests;

/// <summary>
/// Hauptwerk aligns a stop to its ranks through the StopRank rows: a run of division keys plays
/// the pipes of a rank, transposed by MIDINoteNumIncrementFromDivisionToRank. Ignoring that
/// mapping is audible - a borrowed stop then plays an octave out, and a stop whose bass and
/// treble come from two ranks loses everything but its first segment.
///
/// The assertions below are read straight from COMPOSITE001_NEOCLASSIC's own StopRank rows.
/// </summary>
public class StopRankMappingTests
{
    private static GoOrgan? Convert(string organName, bool allPerspectives = false)
    {
        string dir = Directory.GetCurrentDirectory();
        string? xml = null, codeMap = null;
        for (int i = 0; i < 10 && xml == null; i++)
        {
            string? parent = Path.GetDirectoryName(dir);
            if (parent == null) break;
            dir = parent;
            string candidate = Path.Combine(dir, organName + ".Organ_Hauptwerk_xml");
            if (File.Exists(candidate)) xml = candidate;
            string map = Path.Combine(dir, "src", "Ripieno.Core", "Resources", "HwObjectsAttributesDict.txt");
            if (File.Exists(map)) codeMap = map;
        }
        if (xml == null) return null; // sample organ not available: nothing to check

        var options = new ConversionOptions
        {
            HwOdfPath = xml,
            OutputPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".organ"),
            SampleSetBasePath = Path.GetDirectoryName(xml)!,
            AttributeCodeMapPath = codeMap,
            AllPerspectives = allPerspectives,
        };
        var result = new ConversionPipeline().ExecuteAsync(options).GetAwaiter().GetResult();
        return result.Organ;
    }

    private static GoStop Stop(GoOrgan organ, string name) =>
        organ.Manuals.SelectMany(m => m.Stops).Single(s => s.Name.Contains(name, StringComparison.OrdinalIgnoreCase));

    [Fact]
    public void SplitStopKeepsBothOfItsRanks()
    {
        var organ = Convert("COMPOSITE001_NEOCLASSIC");
        if (organ == null) return;

        // "HW - PRAESTANT 16": keys 1-12 from the "1-12" rank, keys 13-54 from the "13-54" rank
        // mapped with an increment of -12.
        var stop = Stop(organ, "PRAESTANT 16");
        Assert.Equal(2, stop.RankRefs.Count);
        Assert.Equal(54, stop.NumberOfAccessiblePipes);

        Assert.Equal(1, stop.RankRefs[0].FirstAccessibleKeyNumber);
        Assert.Equal(12, stop.RankRefs[0].PipeCount);

        Assert.Equal(13, stop.RankRefs[1].FirstAccessibleKeyNumber);
        Assert.Equal(1, stop.RankRefs[1].FirstPipeNumber); // key 48 - 12 = pipe note 36, the first
        Assert.Equal(42, stop.RankRefs[1].PipeCount);
    }

    [Fact]
    public void BorrowedStopStartsAtTheTransposedPipe()
    {
        var organ = Convert("COMPOSITE001_NEOCLASSIC");
        if (organ == null) return;

        // "HW - GROSS GEDACKT 8" borrows a rank whose pipes start at MIDI 48 with an increment
        // of +12: its first key must land on the rank's first pipe, not twelve pipes further up.
        var stop = Stop(organ, "GROSS GEDACKT 8");
        var borrowed = stop.RankRefs.Single(r => organ.Ranks[r.RankNumber - 1].FirstMidiNoteNumber == 48);
        Assert.Equal(1, borrowed.FirstPipeNumber);
        Assert.Equal(1, borrowed.FirstAccessibleKeyNumber);
        Assert.Equal(44, borrowed.PipeCount);
    }

    [Fact]
    public void MicrophonePerspectivesOfTheSameRankCollapseToOne()
    {
        var organ = Convert("COMPOSITE001_NEOCLASSIC");
        if (organ == null) return;

        // Every rank of this composite set exists as DIR / DIFF / DIST; GrandOrgue plays one.
        var stop = Stop(organ, "HW - PRAESTANT 8");
        var rank = organ.Ranks[stop.RankRefs.Single().RankNumber - 1];
        Assert.StartsWith("DIR", rank.Name, StringComparison.Ordinal);
    }

    [Fact]
    public void AllPerspectivesOption_PlaysThemTogetherAtTheSameLoudness()
    {
        var organ = Convert("COMPOSITE001_NEOCLASSIC", allPerspectives: true);
        if (organ == null) return;

        var stop = Stop(organ, "HW - PRAESTANT 8");
        var ranks = stop.RankRefs.Select(r => organ.Ranks[r.RankNumber - 1]).ToList();
        Assert.Equal(new[] { "DIR", "DIFF", "DIST" }, ranks.Select(r => r.Name.Split(' ')[0]).ToArray());
        // Three uncorrelated recordings add up to +4.8 dB: each one is lowered by that much
        Assert.All(ranks, r => Assert.Equal(-4.8f, r.Gain));
        // Same keys for all three
        Assert.Single(stop.RankRefs.Select(r => (r.FirstAccessibleKeyNumber, r.FirstPipeNumber, r.PipeCount)).Distinct());
    }
}
