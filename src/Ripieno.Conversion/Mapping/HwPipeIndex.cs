using Ripieno.Core.Models.Hw;

namespace Ripieno.Conversion.Mapping;

/// <summary>
/// The pipe-related HW rows grouped by their parent, built once per conversion. Looking them up
/// with a scan of the whole table for every pipe made the stop step quadratic: a large organ has
/// tens of thousands of layers, attacks and releases. Each group keeps the table's order.
/// </summary>
public class HwPipeIndex
{
    public ILookup<int, HwObject> StopRanksByStop { get; }
    public ILookup<int, HwObject> PipesByRank { get; }
    public ILookup<int, HwObject> LayersByPipe { get; }
    public ILookup<int, HwObject> AttacksByLayer { get; }
    public ILookup<int, HwObject> ReleasesByLayer { get; }

    public HwPipeIndex(HwObjectGraph graph)
    {
        // StopRank: a=StopID; Pipe: b=RankID; Layer: b=PipeID; Attack/Release: b=LayerID
        StopRanksByStop = graph.GetObjectsByType("StopRank").ToLookup(sr => Attr(sr, "StopID", "a"));
        PipesByRank = graph.GetObjectsByType("Pipe_SoundEngine01").ToLookup(p => Attr(p, "RankID", "b"));
        LayersByPipe = graph.GetObjectsByType("Pipe_SoundEngine01_Layer").ToLookup(l => Attr(l, "PipeID", "b"));
        AttacksByLayer = graph.GetObjectsByType("Pipe_SoundEngine01_AttackSample").ToLookup(a => Attr(a, "LayerID", "b"));
        ReleasesByLayer = graph.GetObjectsByType("Pipe_SoundEngine01_ReleaseSample").ToLookup(r => Attr(r, "LayerID", "b"));
    }

    private static int Attr(HwObject obj, string fullName, string code)
        => obj.GetInt(fullName, obj.GetInt(code, 0));
}
