namespace Ripieno.Player.Engine.Model;

public enum DrawstopFunction { Input, And, Or, Not, Nand, Nor, Xor }

/// <summary>
/// GrandOrgue's GODrawstop: anything with an on/off state. An Input drawstop is set by the player
/// (or a combination); the others are read-only and follow the switches they reference.
/// </summary>
public abstract class Drawstop
{
    private readonly List<Drawstop> _controlling = new();
    private readonly List<Drawstop> _controlled = new();

    protected Drawstop(string name, DrawstopFunction function)
    {
        Name = name;
        Function = function;
    }

    public string Name { get; }
    public DrawstopFunction Function { get; }
    public bool IsEngaged { get; private set; }
    public bool IsReadOnly => Function != DrawstopFunction.Input;

    /// <summary>GCState of the ODF: -1 = untouched by General Cancel, 0 = off, 1 = on.</summary>
    public int GcState { get; init; }
    public bool StoreInDivisional { get; init; } = true;
    public bool StoreInGeneral { get; init; } = true;
    public bool Displayed { get; init; }

    /// <summary>Some stop, coupler, tremulant or logic switch follows this one (a switch that drives nothing has no effect).</summary>
    public bool ControlsOthers => _controlled.Count > 0;

    /// <summary>What follows this one.</summary>
    internal IReadOnlyList<Drawstop> Controlled => _controlled;

    /// <summary>Raised on the thread that changed the state (UI or MIDI).</summary>
    public event Action<Drawstop>? StateChanged;

    internal void AddControlling(Drawstop source)
    {
        _controlling.Add(source);
        source._controlled.Add(this);
    }

    /// <summary>The switches that drive this one (read-only drawstops).</summary>
    internal IReadOnlyList<Drawstop> Controlling => _controlling;

    /// <summary>Nothing draws it: an added coupler while its bar is off (<see cref="OrganController.AddedCouplersInUse"/>).</summary>
    internal bool OutOfUse { get; set; }

    private readonly List<Drawstop> _excluded = new();

    /// <summary>A drawstop that goes in when the organist pulls this one: the other positions of the same lever (GoSwitch.Excludes).</summary>
    internal void AddExcluded(Drawstop other) => _excluded.Add(other);

    /// <summary>True when pulling this one pushes <paramref name="other"/> in, or the other way round: two positions of one lever.</summary>
    internal bool SameLeverAs(Drawstop other) => _excluded.Contains(other) || other._excluded.Contains(this);

    /// <summary>
    /// How many stops, couplers or tremulants pulling this one pulls: without the switches that only draw a picture, and
    /// without those that work the other way round (Not), which it silences.
    /// </summary>
    private int Pulls => _controlled.Count(Pulled);

    private static bool Pulled(Drawstop d) => d.Function is not (DrawstopFunction.Not or DrawstopFunction.Nand or DrawstopFunction.Nor)
                                              && (d is not SwitchControl || d.Pulls > 0);

    /// <summary>
    /// Whether this switch is the knob of <paramref name="stop"/> alone, so pushing it in takes away that stop and no other.
    /// The noises of the knob itself (25 Dec 2026, Giubiasco: each knob also drives its «Stop attack/release noise») are
    /// not other stops: they go with the knob. So do the one-pipe sounds no line of the ODF marks as noises
    /// (29 Dec 2026, Cracov, Giubiasco, Norrfjarden as GrandOrgue has them: «Stop attack noise…»). Asked for a noise, every stop counts.
    /// </summary>
    private bool IsOwnKnobOf(Drawstop stop) =>
        (stop is StopControl { IsNoise: true } ? Pulls : _controlled.Count(d => Pulled(d) && (d == stop || !GoesWithKnob(d)))) == 1;

    /// <summary>A sound of the knob itself, no stop of its own: a noise, or a single pipe that sounds while drawn.</summary>
    internal static bool GoesWithKnob(Drawstop d) => d is StopControl s && (s.IsNoise || s.IsForEffects);

    // GODrawstop's internal states, ORed into IsEngaged: the organist's own (_user) and the
    // layers a crescendo in add mode or the Tutti put on top of it (DrawstopLayers bits)
    private bool _user;
    private int _layers;

    /// <summary>A crescendo or the Tutti holds it on: the organist cannot move it now.</summary>
    public bool IsHeldByLayer => _layers != 0;

    /// <summary>The organist's own state, without what a crescendo or the Tutti adds.</summary>
    internal bool UserState => _user;

    /// <summary>
    /// What the player does: ignored on read-only drawstops and, as GODrawstop::SetButtonState,
    /// while a crescendo or the Tutti holds the drawstop.
    /// </summary>
    public void Set(bool on)
    {
        if (IsReadOnly || _layers != 0) return;
        if (on) foreach (var other in _excluded) other.Set(false);   // before: never both sounding, not even for a moment
        SetUser(on);
    }

    /// <summary>A combination sets the organist's state even under a crescendo (SetCombinationState with no name).</summary>
    internal void SetUser(bool on)
    {
        if (IsReadOnly || (on && OutOfUse)) return;
        _user = on;
        SetResult(_user || _layers != 0);
    }

    internal void SetLayer(int layer, bool on)
    {
        if (IsReadOnly || (on && OutOfUse)) return;
        _layers = on ? _layers | layer : _layers & ~layer;
        SetResult(_user || _layers != 0);
    }

    /// <summary>General Cancel with GCState=0: every internal state goes (GODrawstop::Reset).</summary>
    internal void ClearAllStates()
    {
        if (IsReadOnly) return;
        _user = false;
        _layers = 0;
        SetResult(false);
    }

    public void Toggle() => Set(!IsEngaged);

    /// <summary>
    /// A drawstop the organist can reach: pulled directly, or (read-only) through the switches that drive it, as on sets
    /// whose drawknobs are switches (Forcalquier, 7 Nov 2026: the hymn's stops were never found nor drawn there).
    /// </summary>
    public bool IsReachable => !IsReadOnly || _controlling.Count > 0;

    /// <summary>
    /// Draws or pushes in this drawstop as the organist would: directly, or through the switches that drive it. A switch
    /// shared with other drawstops is only ever turned on, never off, so pushing this one in leaves the others alone.
    /// </summary>
    public void Engage(bool on)
    {
        // (one at a time: what a switch moved changes is seen before the next is asked)
        foreach (var (control, state) in Hand(on, live: true)) control.Set(state);
    }

    /// <summary>
    /// What the organist's hand moves to draw or push in this drawstop: itself, or (read-only) the switches that drive it.
    /// The one owner of that: <see cref="Engage"/> moves them now, a ready-made registration stores them
    /// (<see cref="Combination.SetSpeaking"/>, 25 Dec 2026: on Azzio and Giubiasco, where every knob is a switch, it stored nothing).
    /// </summary>
    /// <param name="live">Now, on the organ as it is: a read-only drawstop already in the state asked is left alone.</param>
    internal IEnumerable<(Drawstop Control, bool On)> Hand(bool on, bool live = false, int depth = 0)
    {
        if (!IsReadOnly) { yield return (this, on); yield break; }
        if (depth > 4 || (live && IsEngaged == on)) yield break;
        bool all = Function == DrawstopFunction.And;
        bool any = Function == DrawstopFunction.Or;
        if (!all && !any) yield break;
        IEnumerable<Drawstop> moved;
        if (on) moved = all ? _controlling : _controlling.Take(1);
        else
        {
            var own = _controlling.Where(d => d.IsOwnKnobOf(this)).ToList();
            // An And stop goes in when one of its own switches does; an Or stop only when all of them do
            moved = all ? own.Take(1) : own;
        }
        foreach (var d in moved)
            foreach (var move in d.Hand(on, live, depth + 1)) yield return move;
    }

    /// <summary>Recomputes a logic drawstop from its switches (GODrawstop::Update).</summary>
    internal void Update()
    {
        if (Function == DrawstopFunction.Input) return;
        bool state = Function switch
        {
            DrawstopFunction.And => _controlling.All(d => d.IsEngaged),
            DrawstopFunction.Nand => !_controlling.All(d => d.IsEngaged),
            DrawstopFunction.Or => _controlling.Any(d => d.IsEngaged),
            DrawstopFunction.Nor => !_controlling.Any(d => d.IsEngaged),
            DrawstopFunction.Xor => _controlling.Count(d => d.IsEngaged) % 2 == 1,
            DrawstopFunction.Not => _controlling.Count > 0 && !_controlling[0].IsEngaged,
            _ => IsEngaged,
        };
        SetResult(state);
    }

    private void SetResult(bool on)
    {
        if (IsEngaged == on) return;
        IsEngaged = on;
        OnStateChanged(on);
        StateChanged?.Invoke(this);
        foreach (var d in _controlled) d.Update();
    }

    /// <summary>Hook for stops, couplers and tremulants to act on the new state.</summary>
    protected virtual void OnStateChanged(bool on) { }

    public static DrawstopFunction ParseFunction(string? text) => text?.Trim().ToLowerInvariant() switch
    {
        "and" => DrawstopFunction.And,
        "or" => DrawstopFunction.Or,
        "not" => DrawstopFunction.Not,
        "nand" => DrawstopFunction.Nand,
        "nor" => DrawstopFunction.Nor,
        "xor" => DrawstopFunction.Xor,
        _ => DrawstopFunction.Input,
    };

    public override string ToString() => Name;
}

public sealed class SwitchControl(string name, DrawstopFunction function) : Drawstop(name, function);
