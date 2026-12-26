namespace Ripieno.Player.Engine.Model;

/// <summary>
/// Undo/redo of the registration: a snapshot of the organist's own drawstop states taken before
/// every recall, General Cancel and crescendo move. An action that changes nothing leaves no step.
/// The memory whose button is lit goes with it (<see cref="LastPushed"/>), so it always tells the stops that are drawn.
/// What a crescendo in add mode or the Tutti lays on top is not part of it: they follow their own control.
/// </summary>
internal sealed class RegistrationHistory(IReadOnlyList<Drawstop> drawstops)
{
    public const int Depth = 100;

    private readonly List<State> _undo = new();
    private readonly List<State> _redo = new();

    private readonly record struct State(bool[] Stops, Combination? Lit);

    /// <summary>The last combination recalled: its button is lit. Set inside a tracked action, given back by undo and redo.</summary>
    public Combination? LastPushed { get; set; }

    // A crescendo sweep is one undo step, not 32
    private bool _lastCoalesced;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    /// <summary>Runs the action, remembering the registration before it if the action changed it.</summary>
    public void Track(Action action, bool coalesce = false)
    {
        var before = Capture();
        action();
        if (Same(before, Capture())) return;
        if (!(coalesce && _lastCoalesced && _undo.Count > 0)) Push(_undo, before);
        _redo.Clear();
        _lastCoalesced = coalesce;
    }

    public bool Undo() => Swap(_undo, _redo);
    public bool Redo() => Swap(_redo, _undo);

    private bool Swap(List<State> from, List<State> to)
    {
        if (from.Count == 0) return false;
        var target = from[^1];
        from.RemoveAt(from.Count - 1);
        Push(to, Capture());
        for (int i = 0; i < drawstops.Count; i++) drawstops[i].SetUser(target.Stops[i]);
        LastPushed = target.Lit;
        _lastCoalesced = false;
        return true;
    }

    private static void Push(List<State> stack, State state)
    {
        if (stack.Count == Depth) stack.RemoveAt(0);
        stack.Add(state);
    }

    private State Capture()
    {
        var state = new bool[drawstops.Count];
        for (int i = 0; i < state.Length; i++) state[i] = drawstops[i].UserState;
        return new State(state, LastPushed);
    }

    private static bool Same(State a, State b) => a.Stops.AsSpan().SequenceEqual(b.Stops);
}
