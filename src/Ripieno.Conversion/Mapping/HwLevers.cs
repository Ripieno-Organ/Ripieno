using Ripieno.Core.Models.Hw;
using static Ripieno.Conversion.Mapping.HwDisplayResolver;

namespace Ripieno.Conversion.Mapping;

/// <summary>
/// A lever with more than one sounding position (17 Dec 2026, Azzio's Sesquialtera: right = off, middle = first rank only,
/// left = both ranks). In Hauptwerk its stops all hang from ONE internal switch, on in every position, and what each
/// position sounds is decided by the amplitude controls of the pipes. Taken stop by stop the organ had one switch that
/// played everything together: the first rank sounded twice, and never alone.
///
/// Here the lever is read the way it is played: each position is a stop, with the pipes heard there.
/// </summary>
public sealed class HwLever
{
    /// <param name="Input">The button that puts the lever in this position</param>
    /// <param name="Name">What the set calls it</param>
    /// <param name="YieldsTo">Positions that win when both buttons are engaged (their inputs)</param>
    /// <param name="Pipes">Ids of the pipes heard</param>
    public sealed record Position(int Input, string Name, IReadOnlyList<int> YieldsTo, IReadOnlySet<int> Pipes);

    public required int ControllingSwitch { get; init; }
    public required IReadOnlyList<HwObject> Stops { get; init; }
    public required IReadOnlyList<Position> Positions { get; init; }
}

/// <summary>Finds the levers of an organ. Any stop that is not on one is converted as always.</summary>
public sealed class HwLevers
{
    /// <summary>More buttons than this on one internal switch are no lever (a tutti, a combination).</summary>
    private const int MostPositions = 4;

    private readonly HwObjectGraph _graph;
    private readonly HwSwitchLogic _logic;
    private readonly HwPipeIndex _index;
    private readonly Dictionary<int, HwLever> _bySwitch = new();

    public HwLevers(HwObjectGraph graph, HwSwitchLogic logic, HwPipeIndex index)
    {
        _graph = graph;
        _logic = logic;
        _index = index;
        foreach (var stops in graph.GetObjectsByType("Stop").OrderBy(s => s.Id).GroupBy(s => A(s, "ControllingSwitchID", "d")))
            if (stops.Key > 0 && Read(stops.Key, stops.ToList()) is { } lever) _bySwitch[stops.Key] = lever;
    }

    public IEnumerable<HwLever> All => _bySwitch.Values;

    public HwLever? Of(HwObject stop) => _bySwitch.GetValueOrDefault(A(stop, "ControllingSwitchID", "d"));

    private HwLever? Read(int controlling, List<HwObject> stops)
    {
        if (_logic.IsClickable(controlling)) return null;
        var inputs = _logic.InputsOfSwitch(controlling);
        if (inputs.Count is < 2 or > MostPositions) return null;

        var pipes = stops.SelectMany(s => _index.StopRanksByStop[s.Id])
            .Where(r => A(r, "ActionTypeCode", "f", 1) == 1 && A(r, "ActionEffectCode", "g", 1) == 1)
            .SelectMany(r => _index.PipesByRank[A(r, "RankID", "d")]).DistinctBy(p => p.Id).ToList();

        // every button must sound the stops by itself: a switch that needs two of them is not a lever
        var alone = inputs.ToDictionary(i => i, i => HwSwitchLogic.With(inputs, i));
        if (alone.Values.Any(s => !_logic.IsOn(controlling, s))) return null;

        var heard = new Dictionary<int, HashSet<int>>();
        foreach (int i in inputs)
        {
            if (Heard(pipes, alone[i]) is not { } set) return null;
            heard[i] = set;
        }
        // pipes no position opens (a layer for something else) sound wherever the lever is drawn, as before
        var never = pipes.Select(p => p.Id).Where(id => !heard.Values.Any(h => h.Contains(id))).ToList();
        foreach (var set in heard.Values) set.UnionWith(never);
        if (heard.Values.All(h => h.SetEquals(heard[inputs.First()]))) return null; // several buttons for the same sound

        var yields = inputs.ToDictionary(i => i, _ => new List<int>());
        foreach (int i in inputs)
            foreach (int j in inputs.Where(j => j > i))
            {
                if (Heard(pipes, HwSwitchLogic.With(inputs, i, j)) is not { } both) return null;
                both.UnionWith(never);
                if (both.SetEquals(heard[j])) yields[i].Add(j);
                else if (both.SetEquals(heard[i])) yields[j].Add(i);
                else if (heard[i].Overlaps(heard[j]) || !both.SetEquals(heard[i].Concat(heard[j]))) return null;
            }

        return new HwLever
        {
            ControllingSwitch = controlling,
            Stops = stops,
            Positions = inputs.Where(i => heard[i].Count > 0)
                .Select(i => new HwLever.Position(i, NameOf(i, stops), yields[i], heard[i])).ToList(),
        };
    }

    /// <summary>The pipes with a layer whose amplitude control is open, null when a control cannot be worked out.</summary>
    private HashSet<int>? Heard(List<HwObject> pipes, HwSwitchLogic.State state)
    {
        var heard = new HashSet<int>();
        foreach (var pipe in pipes)
            foreach (var layer in _index.LayersByPipe[pipe.Id])
            {
                int control = A(layer, "AmpLvl_ScalingContinuousControlID", "s");
                if (control > 0)
                {
                    if (_logic.ValueOf(control, state) is not { } value) return null;
                    if (value < 1) continue;
                }
                heard.Add(pipe.Id);
                break;
            }
        return heard;
    }

    /// <summary>The stop made for the same assignment code as the button, else the button's own name.</summary>
    private string NameOf(int input, List<HwObject> stops)
    {
        var button = _graph.GetObject("Switch", input);
        int code = button != null ? A(button, "DefaultInputOutputSwitchAsgnCode", "c") : 0;
        var same = code > 0 ? stops.Where(s => A(s, "Hint_DefaultAssignmentCodeOfAssocInputOutputSwitch", "e") == code).ToList() : [];
        return (same.Count == 1 ? S(same[0], "Name", "b") : null) ?? (button != null ? S(button, "Name", "b") : null) ?? $"Stop {input}";
    }
}
