using Ripieno.Core.Models.Hw;
using static Ripieno.Conversion.Mapping.HwDisplayResolver;

namespace Ripieno.Conversion.Mapping;

/// <summary>
/// Organs with stops but not one StopRank row (17 Dec 2026, Piotr Grabowski's Düren demo: it came out with 0 stops). There
/// the stop action is wired by hand: the pallet switch of every pipe is engaged by the switch of a key of the division on
/// condition that the switch of the stop is engaged, often through a few switches more (tremmed ranks, pipe delays).
///
/// Here that wiring is read back into the StopRank rows Hauptwerk would otherwise have: which rank a stop plays, from which
/// key and with which shift. An organ that has StopRank rows of its own is never touched.
/// </summary>
public static class HwPalletWiring
{
    /// <summary>Switches between a pallet and its key: no set seen has more than 3.</summary>
    private const int MostSteps = 8;

    private readonly record struct Mapping(int Division, int Stop, int Rank, int Key, int Pipe);

    /// <summary>Adds the rows to the graph and returns how many.</summary>
    public static int AddStopRanks(HwObjectGraph graph)
    {
        if (graph.GetObjectCount("StopRank") > 0 || graph.GetObjectCount("Stop") == 0) return 0;

        var keys = new Dictionary<int, (int Division, int Note)>();
        foreach (var input in graph.GetObjectsByType("DivisionInput"))
            keys.TryAdd(A(input, "SwitchID", "b"), (A(input, "DivisionID", "a"), A(input, "NormalMIDINoteNumber", "c", 60)));
        var stops = graph.GetObjectsByType("Stop").Where(s => A(s, "ControllingSwitchID", "d") > 0)
            .ToLookup(s => A(s, "ControllingSwitchID", "d"), s => (s.Id, Division: A(s, "DivisionID", "c")));
        var engaging = graph.GetObjectsByType("SwitchLinkage").Where(l => A(l, "EngageLinkActionCode", "f", 1) == 1 && B(l, "SourceSwitchLinkIfEngaged", "d", true))
            .ToLookup(l => A(l, "DestSwitchID", "b"), l => (Source: A(l, "SourceSwitchID", "a"), Condition: A(l, "ConditionSwitchID", "c"), On: HwDisplayResolver.ConditionOn(l, "e")));
        var logic = new HwSwitchLogic(graph);
        var rest = HwSwitchLogic.With(new HashSet<int>());

        // what the tremulants hang from, as buttons
        var tremulants = graph.GetObjectsByType("Tremulant").SelectMany(t => logic.InputsOfSwitch(A(t, "ControllingSwitchID", "c"))).ToHashSet();

        var found = new HashSet<Mapping>();
        foreach (var pipe in graph.GetObjectsByType("Pipe_SoundEngine01"))
            Walk(pipe, A(pipe, "ControllingPalletSwitchID", "c"), [], 0, []);

        var rows = Rows(found).ToList();
        for (int i = 0; i < rows.Count; i++)
        {
            var (stop, rank, first, count, shift) = rows[i];
            var row = new HwObject("StopRank", i + 1);
            row.SetAttribute("StopID", stop.ToString());
            row.SetAttribute("RankID", rank.ToString());
            row.SetAttribute("ActionTypeCode", "1");
            row.SetAttribute("ActionEffectCode", "1");
            row.SetAttribute("MIDINoteNumOfFirstMappedDivisionInputNode", first.ToString());
            row.SetAttribute("NumberOfMappedDivisionInputNodes", count.ToString());
            row.SetAttribute("MIDINoteNumIncrementFromDivisionToRank", shift.ToString());
            graph.Add(row);
        }
        return rows.Count;

        // Back from a pallet to the keys that open it: the stops met as conditions are the stops that play the pipe, any
        // other condition is a way of playing (pipe delays on or off), but a rank opened only with the tremulant on is the
        // tremmed twin of the stop's own
        void Walk(HwObject pipe, int at, IReadOnlyList<int> drawn, int steps, HashSet<int> seen)
        {
            if (at <= 0 || steps > MostSteps || !seen.Add(at)) return;
            if (keys.TryGetValue(at, out var key))
                foreach (int sw in drawn)
                    foreach (var stop in stops[sw].Where(s => s.Division == key.Division))
                        found.Add(new Mapping(key.Division, stop.Id, A(pipe, "RankID", "b"), key.Note, A(pipe, "NormalMIDINoteNumber", "d", 60)));
            else
                foreach (var (source, condition, on) in engaging[at])
                    if (condition > 0 && on && stops.Contains(condition)) Walk(pipe, source, [.. drawn, condition], steps + 1, seen);
                    else if (condition <= 0 || logic.IsOn(condition, rest) == on || !logic.InputsOfSwitch(condition).Overlaps(tremulants)) Walk(pipe, source, drawn, steps + 1, seen);
            seen.Remove(at);
        }
    }

    /// <summary>One row for every run of keys in a line with the same distance to their pipes.</summary>
    private static IEnumerable<(int Stop, int Rank, int First, int Count, int Shift)> Rows(IEnumerable<Mapping> found)
    {
        foreach (var rank in found.GroupBy(m => (m.Stop, m.Rank)).OrderBy(g => g.Key.Stop).ThenBy(g => g.Key.Rank))
            foreach (var shift in rank.GroupBy(m => m.Pipe - m.Key).OrderBy(g => g.Key))
            {
                var notes = shift.Select(m => m.Key).Distinct().Order().ToList();
                for (int i = 0; i < notes.Count; i++)
                {
                    int first = i;
                    while (i + 1 < notes.Count && notes[i + 1] == notes[i] + 1) i++;
                    yield return (rank.Key.Stop, rank.Key.Rank, notes[first], i - first + 1, shift.Key);
                }
            }
    }
}
