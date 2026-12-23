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

    /// <summary>Raised on the thread that changed the state (UI or MIDI).</summary>
    public event Action<Drawstop>? StateChanged;

    internal void AddControlling(Drawstop source)
    {
        _controlling.Add(source);
        source._controlled.Add(this);
    }

    private readonly List<Drawstop> _excluded = new();

    /// <summary>A drawstop that goes in when the organist pulls this one: the other positions of the same lever (GoSwitch.Excludes).</summary>
    internal void AddExcluded(Drawstop other) => _excluded.Add(other);

    /// <summary>
    /// How many stops, couplers or tremulants pulling this one pulls: without the switches that only draw a picture, and
    /// without those that work the other way round (Not), which it silences.
    /// </summary>
    private int Pulls => _controlled.Count(d => d.Function is not (DrawstopFunction.Not or DrawstopFunction.Nand or DrawstopFunction.Nor)
                                                && (d is not SwitchControl || d.Pulls > 0));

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
        if (IsReadOnly) return;
        _user = on;
        SetResult(_user || _layers != 0);
    }

    internal void SetLayer(int layer, bool on)
    {
        if (IsReadOnly) return;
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
    public void Engage(bool on, int depth = 0)
    {
        if (!IsReadOnly) { Set(on); return; }
        if (depth > 4 || IsEngaged == on) return;
        bool all = Function == DrawstopFunction.And;
        bool any = Function == DrawstopFunction.Or;
        if (!all && !any) return;
        if (on)
        {
            if (all) foreach (var d in _controlling) d.Engage(true, depth + 1);
            else if (_controlling.Count > 0) _controlling[0].Engage(true, depth + 1);
        }
        else
        {
            var own = _controlling.Where(d => d.Pulls == 1).ToList();
            // An And stop goes in when one of its own switches does; an Or stop only when all of them do
            if (all) { if (own.Count > 0) own[0].Engage(false, depth + 1); }
            else foreach (var d in own) d.Engage(false, depth + 1);
        }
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
