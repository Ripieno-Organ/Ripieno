using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Model;

namespace Ripieno.Player.Tests;

/// <summary>Old GrandOrgue files (stops holding their own pipes, REF: pipes, comments after numbers, gaps in the numbering).</summary>
public sealed class OldStyleOrganTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "gos-oldstyle-" + Guid.NewGuid().ToString("N"));

    public OldStyleOrganTests() => Directory.CreateDirectory(Path.Combine(_dir, "s"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private string Write(string stops, string refTarget = "REF:01:001:002")
    {
        File.WriteAllBytes(Path.Combine(_dir, "s", "a.wav"), TestWav.Sine(480, 0.3));
        File.WriteAllBytes(Path.Combine(_dir, "s", "b.wav"), TestWav.Sine(480, 0.3));
        string text = $"""
            [Organ]
            NumberOfManuals=1
            HasPedals=N
            [Manual001]
            Name=Great
            {stops}
            [Stop011]
            Name=Base
            NumberOfLogicalPipes=2
            NumberOfAccessiblePipes=2
            Pipe001=.\s\a.wav
            Pipe002=.\s\b.wav
            [Stop021]
            Name=Shared
            NumberOfLogicalPipes=2
            NumberOfAccessiblePipes=2
            Pipe001={refTarget}
            Pipe002=dummy
            """;
        string path = Path.Combine(_dir, "Old.organ");
        File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    public void Non_contiguous_stop_numbers_with_trailing_comments_load_and_a_REF_pipe_is_resolved()
    {
        var loaded = OrganLoader.Load(Write("NumberOfStops=2\nStop001=011\t;Base 8'\nStop002=021 ; Shared"));

        Assert.Equal(2, loaded.Odf.Manuals[0].Stops.Count);
        var ranks = new OrganRanks(loaded.Odf);
        Assert.Equal(2, ranks.Ranks.Count);
        var target = ranks.ResolveReference(loaded.Odf, "REF:01:001:002");
        Assert.Equal(0, target!.Value.Rank);
        Assert.Equal(1, target.Value.Pipe);
        Assert.Empty(loaded.Warnings);
        Assert.Empty(loaded.MissingFiles);
    }

    [Fact]
    public void A_stop_pointing_to_a_missing_section_and_a_dead_REF_are_reported()
    {
        var loaded = OrganLoader.Load(Write("NumberOfStops=3\nStop001=011\nStop002=021\nStop003=099", refTarget: "REF:01:007:001"));

        Assert.Equal(2, loaded.Odf.Manuals[0].Stops.Count);
        Assert.Contains(loaded.Warnings, w => w.Contains("Stop099"));
        Assert.Contains(loaded.Warnings, w => w.Contains("REF:01:007:001"));
    }

    [Fact]
    public void Pibrac_loads_every_stop_and_pipe()
    {
        string? dir = AppContext.BaseDirectory;
        string? organ = null;
        while (dir != null && organ == null)
        {
            string candidate = Path.Combine(dir, "Sampleset", "Orgue de Pibrac", "Orgue de Pibrac", "Pibrac original v1-2.organ");
            if (File.Exists(candidate)) organ = candidate;
            dir = Path.GetDirectoryName(dir);
        }
        if (organ == null) return; // sample set not on this machine

        // The smallest reserve: this test is about what the loader reads, and the PC guard (1.5 GB free at least) stopped the
        // load when the full suite ran on a busy PC (11 Nov 2026: 0.8 GB free, the test failed; alone it passed)
        var loaded = OrganLoader.Load(organ, compression: new SampleCompression(CompressionMode.Off) { ReserveBytes = 1 });
        var ranks = new OrganRanks(loaded.Odf);

        Assert.Equal(18, loaded.Odf.Manuals.Sum(m => m.Stops.Count));
        Assert.Equal(18, ranks.Ranks.Count);
        Assert.Equal(873, ranks.TotalPipes);
        Assert.Empty(loaded.MissingFiles);
        Assert.Empty(loaded.BrokenFiles);
        Assert.Empty(loaded.Warnings);
        Assert.Equal(873 + 1 + Engine.Sound.SyntheticStopAction.PipeCount, loaded.Sound.Pipes.Length);   // + Ripieno's own blower (Pibrac's set has none) and drawstop noises
        Assert.Equal(873, loaded.Sound.SyntheticBlower);
        int audible = loaded.Sound.Pipes.Count(p => p != null) - 1 - Engine.Sound.SyntheticStopAction.PipeCount;
        Assert.Equal(719, audible);   // the other 154 pipes are REF: pipes sharing a sample
    }
}
