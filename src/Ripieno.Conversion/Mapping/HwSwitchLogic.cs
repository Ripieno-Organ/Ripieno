using Ripieno.Core.Models.Hw;
using static Ripieno.Conversion.Mapping.HwDisplayResolver;

namespace Ripieno.Conversion.Mapping;

/// <summary>
/// What the switches and continuous controls of a Hauptwerk organ are worth once the organist has engaged some of its
/// buttons: the one owner of that reasoning (17 Dec 2026, Azzio: a lever of three positions). Hauptwerk works by events
/// (linkage rows that engage, disengage or copy a value); here the state they settle on is computed, which is all a
/// GrandOrgue organ can say.
///
/// An INPUT is a button the organist clicks. The same button drawn on two pages is two switches that copy each other:
/// one input, called by its lowest switch id.
/// </summary>
public sealed class HwSwitchLogic
{
    private sealed record SwitchRow(int Source, int Dest, int Condition, bool SourceOn, bool ConditionOn, int Action);
    private sealed record ControlRow(int Source, int Condition, bool ConditionOn, bool Invert, double Increment, double Coefficient);
    private sealed record ProductRow(int First, double FirstIncrement, double FirstCoefficient, int Second, double SecondIncrement,
        double SecondCoefficient, double Increment, double Coefficient, int Operation);

    // EngageLinkActionCode of a SwitchLinkage row
    private const int Engages = 1, Disengages = 2;
    /// <summary>BinaryOperationCode of a ContinuousControlDoubleLinkage row whose result is the product of its two sources.</summary>
    private const int Product = 7;
    private const double FullScale = 127;

    private readonly HwObjectGraph _graph;
    private readonly List<SwitchRow> _rows = new();
    private readonly ILookup<int, SwitchRow> _engaging;
    private readonly ILookup<int, ControlRow> _controlRows;
    private readonly ILookup<int, ProductRow> _productRows;
    private readonly ILookup<int, HwObject> _stages;
    private readonly Dictionary<int, int> _inputOf = new();

    public HwSwitchLogic(HwObjectGraph graph)
    {
        _graph = graph;
        foreach (var l in graph.GetObjectsByType("SwitchLinkage"))
            _rows.Add(new SwitchRow(A(l, "SourceSwitchID", "a"), A(l, "DestSwitchID", "b"), A(l, "ConditionSwitchID", "c"),
                B(l, "SourceSwitchLinkIfEngaged", "d", true), HwDisplayResolver.ConditionOn(l, "e"), A(l, "EngageLinkActionCode", "f", Engages)));
        _engaging = _rows.Where(r => r.Action == Engages && r.Source > 0).ToLookup(r => r.Dest);
        _controlRows = graph.GetObjectsByType("ContinuousControlLinkage").ToLookup(l => A(l, "DestControlID", "b"),
            l => new ControlRow(A(l, "SourceControlID", "a"), A(l, "ConditionSwitchID", "h"), HwDisplayResolver.ConditionOn(l, "i"),
                B(l, "InvertSourceControlValue", "k"), D(l, "SourceControlValueIncrement", "l", 0), D(l, "SourceControlValueCoefficient", "m", 1)));
        _productRows = graph.GetObjectsByType("ContinuousControlDoubleLinkage").ToLookup(l => A(l, "DestControl_ID", "i"),
            l => new ProductRow(A(l, "FirstSourceControl_ID", "c"), D(l, "FirstSourceControl_Increment", "d", 0), D(l, "FirstSourceControl_Coefficient", "e", 1),
                A(l, "SecondSourceControl_ID", "f"), D(l, "SecondSourceControl_Increment", "g", 0), D(l, "SecondSourceControl_Coefficient", "h", 1),
                D(l, "DestControl_Increment", "j", 0), D(l, "DestControl_Coefficient", "k", 1), A(l, "BinaryOperationCode", "b")));
        _stages = graph.GetObjectsByType("ContinuousControlImageSetStage").ToLookup(s => A(s, "ImageSetID", "a"));
        FindMirrors();
    }

    private static double D(HwObject o, string name, string code, double def) => o.GetDouble(name, o.GetDouble(code, def));

    // ---------- inputs ----------

    public bool IsClickable(int switchId) => _graph.GetObject("Switch", switchId) is { } s && B(s, "Clickable", "i");

    private void FindMirrors()
    {
        var copies = _rows.Where(r => r.Action == Engages && r.SourceOn && r.Condition <= 0 && IsClickable(r.Source) && IsClickable(r.Dest))
            .Select(r => (r.Source, r.Dest)).ToHashSet();
        var twins = copies.Where(c => copies.Contains((c.Dest, c.Source))).ToLookup(c => c.Source, c => c.Dest);
        foreach (int start in twins.Select(g => g.Key).OrderBy(i => i))
        {
            if (_inputOf.ContainsKey(start)) continue;
            var queue = new Queue<int>([start]);
            while (queue.Count > 0)
            {
                int id = queue.Dequeue();
                if (!_inputOf.TryAdd(id, start)) continue;
                foreach (int twin in twins[id]) queue.Enqueue(twin);
            }
        }
    }

    /// <summary>The input a clickable switch belongs to (itself, or the switch it copies on another page).</summary>
    public int InputOf(int switchId) => _inputOf.GetValueOrDefault(switchId, switchId);

    /// <summary>The switches that are this input: the button of every page.</summary>
    public IEnumerable<int> SwitchesOf(int input) => _inputOf.Where(p => p.Value == input).Select(p => p.Key).DefaultIfEmpty(input);

    /// <summary>The inputs a switch depends on, itself when the organist clicks it.</summary>
    public IReadOnlySet<int> InputsOfSwitch(int switchId)
    {
        var inputs = new SortedSet<int>();
        CollectInputs(switchId, inputs, []);
        return inputs;
    }

    private void CollectInputs(int switchId, SortedSet<int> inputs, HashSet<int> seen)
    {
        if (switchId <= 0 || !seen.Add(switchId)) return;
        if (IsClickable(switchId)) { inputs.Add(InputOf(switchId)); return; }
        foreach (var row in _engaging[switchId])
        {
            CollectInputs(row.Source, inputs, seen);
            CollectInputs(row.Condition, inputs, seen);
        }
    }

    /// <summary>The inputs a continuous control depends on; null when it also follows something that is no button (a shoe, a slider).</summary>
    public IReadOnlySet<int>? InputsOfControl(int controlId)
    {
        var inputs = new SortedSet<int>();
        var switches = new HashSet<int>();
        var seen = new HashSet<int>();
        var queue = new Queue<int>([controlId]);
        while (queue.Count > 0)
        {
            int id = queue.Dequeue();
            if (id <= 0 || !seen.Add(id)) continue;
            if (_graph.GetObject("ContinuousControl", id) is { } c && (B(c, "Clickable", "h") || B(c, "AccessibleForInput", "d"))) return null;
            foreach (var row in _controlRows[id])
            {
                queue.Enqueue(row.Source);
                CollectInputs(row.Condition, inputs, switches);
            }
            foreach (var row in _productRows[id])
            {
                queue.Enqueue(row.First);
                queue.Enqueue(row.Second);
            }
        }
        return inputs;
    }

    /// <summary>The inputs that go off when this one is engaged: a radio group, or rows that disengage.</summary>
    public IReadOnlySet<int> ExcludedBy(int input)
    {
        var excluded = new SortedSet<int>();
        foreach (var row in _rows.Where(r => r.Action == Disengages && r.SourceOn && IsClickable(r.Source) && InputOf(r.Source) == input && IsClickable(r.Dest)))
        {
            int other = InputOf(row.Dest);
            // a condition on one of the two buttons themselves says nothing more; one on a third switch does
            if (row.Condition <= 0 || row.ConditionOn && (InputOf(row.Condition) == other || InputOf(row.Condition) == input)) excluded.Add(other);
        }
        var own = SwitchesOf(input).ToHashSet();
        var members = _graph.GetObjectsByType("SwitchExclusiveSelectGroupElement").Select(e => (Switch: A(e, "SwitchID", "a"), Group: A(e, "GroupID", "b"))).ToList();
        var groups = members.Where(m => own.Contains(m.Switch)).Select(m => m.Group).ToHashSet();
        foreach (var m in members)
            if (groups.Contains(m.Group) && IsClickable(m.Switch)) excluded.Add(InputOf(m.Switch));
        excluded.Remove(input);
        return excluded;
    }

    // ---------- states ----------

    /// <summary>Which of some inputs are engaged; every other button of the organ is as the organ opens.</summary>
    public sealed record State(IReadOnlySet<int> Inputs, IReadOnlySet<int> Engaged)
    {
        internal Dictionary<int, bool> Switches { get; } = new();
        internal Dictionary<int, double?> Controls { get; } = new();
    }

    public static State With(IReadOnlySet<int> inputs, params int[] engaged) => new(inputs, engaged.ToHashSet());

    public bool IsOn(int switchId, State state)
    {
        if (switchId <= 0) return false;
        if (state.Switches.TryGetValue(switchId, out bool known)) return known;
        bool rest = _graph.GetObject("Switch", switchId) is { } s && B(s, "DefaultToEngaged", "e");
        bool clickable = IsClickable(switchId);
        if (clickable && state.Inputs.Contains(InputOf(switchId))) return state.Switches[switchId] = state.Engaged.Contains(InputOf(switchId));
        var rows = _engaging[switchId].ToList();
        if (clickable || rows.Count == 0) return state.Switches[switchId] = rest;
        state.Switches[switchId] = rest; // what a loop of rows finds
        return state.Switches[switchId] = rows.Any(r => IsOn(r.Source, state) == r.SourceOn
                                                       && (r.Condition <= 0 || IsOn(r.Condition, state) == r.ConditionOn));
    }

    /// <summary>The value (0..127) a control settles on, null when a row works in a way not known here.</summary>
    public double? ValueOf(int controlId, State state)
    {
        if (state.Controls.TryGetValue(controlId, out var known)) return known;
        double rest = _graph.GetObject("ContinuousControl", controlId) is { } c ? D(c, "DefaultValue", "f", 0) : 0;
        state.Controls[controlId] = rest;
        double? value = rest;
        foreach (var row in _controlRows[controlId])
        {
            if (row.Condition > 0 && IsOn(row.Condition, state) != row.ConditionOn) continue;
            value = ValueOf(row.Source, state) is { } v ? Clamp(((row.Invert ? FullScale - v : v) + row.Increment) * row.Coefficient) : null;
        }
        foreach (var row in _productRows[controlId])
        {
            if (row.Operation != Product || ValueOf(row.First, state) is not { } a || ValueOf(row.Second, state) is not { } b) { value = null; continue; }
            value = Clamp(((a + row.FirstIncrement) * row.FirstCoefficient * (b + row.SecondIncrement) * row.SecondCoefficient / FullScale
                           + row.Increment) * row.Coefficient);
        }
        return state.Controls[controlId] = value;
    }

    private static double Clamp(double v) => Math.Clamp(v, 0, FullScale);

    /// <summary>The picture (index within its set) a control shows at a value, 0 when its set has no stages.</summary>
    public int PictureAt(int imageSetId, double value)
    {
        var stages = _stages[imageSetId].OrderBy(s => D(s, "HighestContinuousControlValue", "b", 0)).ToList();
        if (stages.Count == 0) return 0;
        var stage = stages.FirstOrDefault(s => value <= D(s, "HighestContinuousControlValue", "b", 0)) ?? stages[^1];
        return A(stage, "ImageSetIndex", "c", 1);
    }
}
