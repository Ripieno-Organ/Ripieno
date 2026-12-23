using Ripieno.Core.Models.Hw;
using Ripieno.Conversion.Mapping;

namespace Ripieno.Conversion.Tests;

/// <summary>
/// Organs with no StopRank rows (17 Dec 2026, Grabowski's Düren demo came out with 0 stops): the pallet of each pipe is
/// engaged by the key on condition of the stop, through a switch for the pipe delays and one for the tremmed twins.
/// </summary>
public class HwPalletWiringTests
{
    private static void Add(HwObjectGraph graph, string type, int id, string values)
    {
        var o = new HwObject(type, id);
        foreach (string pair in values.Split(' ')) o.SetAttribute(pair.Split('=')[0], pair.Split('=')[1]);
        graph.Add(o);
    }

    private static HwObjectGraph Organ()
    {
        var graph = new HwObjectGraph();
        int link = 0;
        void Link(int source, int dest, int condition = 0, bool conditionOn = true) =>
            Add(graph, "SwitchLinkage", ++link, $"SourceSwitchID={source} DestSwitchID={dest} ConditionSwitchID={condition} ConditionSwitchLinkIfEngaged={(conditionOn ? "Y" : "N")} EngageLinkActionCode=1");
        Add(graph, "Switch", 5, "Clickable=Y");                        // the stop, as drawn
        Add(graph, "Switch", 50, "Clickable=N");                       // and as it works
        Add(graph, "Switch", 7, "Clickable=Y DefaultToEngaged=Y");     // pipe delays, on as the organ opens
        Add(graph, "Switch", 8, "Clickable=Y");                        // the tremulant
        Add(graph, "Switch", 80, "Clickable=N");
        Add(graph, "Stop", 1, "Name=Gambe DivisionID=2 ControllingSwitchID=50");
        Add(graph, "Tremulant", 1, "ControllingSwitchID=80");
        Link(5, 50);
        Link(8, 80);
        for (int note = 36; note <= 41; note++)
        {
            int key = 100 + note, route = 200 + note, plain = 300 + note, tremmed = 400 + note;
            Add(graph, "DivisionInput", note, $"DivisionID=2 SwitchID={key} NormalMIDINoteNumber={note}");
            Link(key, route, 50);
            Link(route, plain, 7, false);
            Link(route, tremmed, 80);
            // the second rank starts at the third key and sounds an octave higher
            Add(graph, "Pipe_SoundEngine01", 1000 + note, $"RankID=1 ControllingPalletSwitchID={plain} NormalMIDINoteNumber={note}");
            if (note >= 38) Add(graph, "Pipe_SoundEngine01", 2000 + note, $"RankID=2 ControllingPalletSwitchID={route} NormalMIDINoteNumber={note + 12}");
            Add(graph, "Pipe_SoundEngine01", 3000 + note, $"RankID=3 ControllingPalletSwitchID={tremmed} NormalMIDINoteNumber={note}");
            Add(graph, "Pipe_SoundEngine01", 4000 + note, $"RankID=4 ControllingPalletSwitchID={key} NormalMIDINoteNumber={note}"); // the key noise
        }
        return graph;
    }

    [Fact]
    public void TheRowsAreReadBackFromThePallets()
    {
        var graph = Organ();
        Assert.Equal(2, HwPalletWiring.AddStopRanks(graph));
        Assert.Equal([(1, 1, 36, 6, 0), (1, 2, 38, 4, 12)], graph.GetObjectsByType("StopRank").Select(r => (r.GetInt("StopID"), r.GetInt("RankID"),
            r.GetInt("MIDINoteNumOfFirstMappedDivisionInputNode"), r.GetInt("NumberOfMappedDivisionInputNodes"), r.GetInt("MIDINoteNumIncrementFromDivisionToRank"))));
    }

    [Fact]
    public void AnOrganWithItsOwnRowsIsNotTouched()
    {
        var graph = Organ();
        Add(graph, "StopRank", 1, "StopID=1 RankID=1");
        Assert.Equal(0, HwPalletWiring.AddStopRanks(graph));
        Assert.Equal(1, graph.GetObjectCount("StopRank"));
    }
}
