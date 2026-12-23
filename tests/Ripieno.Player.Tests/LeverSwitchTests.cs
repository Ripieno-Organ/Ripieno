using Ripieno.Core.Models.Go;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

/// <summary>The buttons of one lever push each other in (GoSwitch.Excludes, 17 Dec 2026, Azzio's Sesquialtera).</summary>
public class LeverSwitchTests
{
    private sealed class NullSink : IPipeSink
    {
        public void PipeOn(int pipe) { }
        public void PipeOff(int pipe) { }
    }

    /// <summary>Switch 1 = one rank, 2 = both, 3 = not 2, 4 = the picture of the middle; stops driven as the converter writes them.</summary>
    private static OrganController Lever()
    {
        var odf = new GoOrgan { ChurchName = "Leva" };
        odf.WindchestGroups.Add(new GoWindchestGroup());
        var rank = new GoRank { Name = "R", NumberOfLogicalPipes = 12 };
        for (int i = 1; i <= 12; i++) rank.Pipes.Add(new GoPipe { PipeNumber = i, SamplePath = $"p{i}.wav" });
        odf.Ranks.Add(rank);
        GoSwitch Switch(string name, string function, params int[] refs)
        {
            var s = new GoSwitch { Name = name, Function = function };
            s.SwitchRefs.AddRange(refs);
            odf.Switches.Add(s);
            return s;
        }
        Switch("una", "Input").Excludes.Add(2);
        Switch("due", "Input").Excludes.Add(1);
        Switch("non due", "Not", 2);
        Switch("figura", "And", 1, 3);
        var manual = new GoManual { Name = "GO" };
        foreach (var (name, refs) in new[] { ("una fila", new[] { 1, 3 }), ("due file", new[] { 2 }) })
        {
            var stop = new GoStop { Name = name, Function = "And", NumberOfAccessiblePipes = 12 };
            stop.SwitchRefs.AddRange(refs);
            stop.RankRefs.Add(new GoStopRankRef { RankNumber = 1, FirstPipeNumber = 1, FirstAccessibleKeyNumber = 1 });
            manual.Stops.Add(stop);
        }
        odf.Manuals.Add(manual);
        var organ = new OrganController(odf, new NullSink());
        organ.Start();
        return organ;
    }

    private static string On(OrganController o) => string.Join(",", o.Manuals[0].Stops.Where(s => s.IsEngaged).Select(s => s.Name));

    [Fact]
    public void Pulling_one_position_leaves_the_other()
    {
        var organ = Lever();
        organ.Switches[0].Toggle();
        Assert.Equal("una fila", On(organ));
        organ.Switches[1].Toggle();
        Assert.Equal("due file", On(organ));
        Assert.False(organ.Switches[0].IsEngaged);
        organ.Switches[0].Toggle(); // back to the middle without passing from off
        Assert.Equal("una fila", On(organ));
        Assert.True(organ.Switches[3].IsEngaged);
        organ.Switches[0].Toggle();
        Assert.Equal("", On(organ));
    }

    [Fact]
    public void A_stop_drawn_by_name_goes_in_again_though_a_picture_follows_its_switch()
    {
        var organ = Lever();
        var one = organ.Manuals[0].Stops[0];
        var both = organ.Manuals[0].Stops[1];
        both.Engage(true);
        one.Engage(true);
        Assert.Equal("una fila", On(organ));
        one.Engage(false);
        Assert.Equal("", On(organ));
        both.Engage(true);
        both.Engage(false);
        Assert.Equal("", On(organ));
    }
}
