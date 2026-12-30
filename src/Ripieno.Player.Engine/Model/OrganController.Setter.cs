namespace Ripieno.Player.Engine.Model;

/// <summary>
/// The setter beyond the ODF's pistons: sequencer, banked generals, crescendo, Tutti,
/// registration undo/redo and the memory lock. They work on every organ, with or without
/// generals and divisionals in its ODF.
/// </summary>
public sealed partial class OrganController
{
    private RegistrationHistory _history = null!;
    private bool _locked;
    private bool _tutti;
    private SetterType _setterType;

    /// <summary>GO's sequencer: 1000 frames, Prev/Next/Current/Home/Insert/Delete.</summary>
    public CombinationSequencer Sequencer { get; private set; } = null!;

    /// <summary>GO's banked generals: 20 banks of 50.</summary>
    public SetterGenerals SetterGenerals { get; private set; } = null!;

    /// <summary>GO's crescendo: 4 banks of 32 steps.</summary>
    public CrescendoControl Crescendo { get; private set; } = null!;

    private void InitSetter()
    {
        _history = new RegistrationHistory(EveryDrawstop.Where(d => !d.IsReadOnly).ToList());
        Sequencer = new CombinationSequencer(this, _combinations.Frames);
        SetterGenerals = new SetterGenerals(this, _combinations.SetterGenerals);
        Crescendo = new CrescendoControl(this, _combinations);
    }

    /// <summary>GO's Regular/Scope/Scoped buttons: how Set stores.</summary>
    public SetterType SetterType
    {
        get => _setterType;
        set { if (_setterType != value) { _setterType = value; SetterChanged?.Invoke(); } }
    }

    /// <summary>
    /// Memory lock: Set goes off and cannot come back, Store/Insert/Delete are refused; pistons
    /// only recall. Saved with the combinations.
    /// </summary>
    public bool CombinationsLocked
    {
        get => _locked;
        set
        {
            if (_locked == value) return;
            _locked = value;
            if (value) _setMode = false;
            SetterChanged?.Invoke();
            CombinationStored?.Invoke();
        }
    }

    /// <summary>
    /// Tutti: every stop and coupler sounds (Unison Off and noise stops excepted), on top of the
    /// registration, which comes back as it was when the Tutti goes off. While on, the drawstops
    /// it holds cannot be pushed in.
    /// </summary>
    public bool Tutti
    {
        get => _tutti;
        set
        {
            if (_tutti == value) return;
            _tutti = value;
            if (value) _tuttiHeld = TuttiControls();
            foreach (var d in _tuttiHeld) d.SetLayer(DrawstopLayers.Tutti, value);
            SetterChanged?.Invoke();
        }
    }

    private List<Drawstop> _tuttiHeld = [];

    /// <summary>
    /// What the Tutti holds on: what the hand would move for each stop and coupler (<see cref="Drawstop.Hand"/>), so on the
    /// organs whose knobs are switches it plays too (27 Dec 2026, user on Azzio: «Tutti» lit and nothing came on). Of two
    /// positions of one lever only one: the one already drawn, else the last (the fuller: «both ranks» after «first rank only»).
    /// </summary>
    private List<Drawstop> TuttiControls()
    {
        var held = new List<Drawstop>();
        foreach (var (control, _) in TuttiDrawstops().SelectMany(d => d.Hand(true)))
        {
            if (held.Contains(control)) continue;
            int lever = held.FindIndex(control.SameLeverAs);
            if (lever < 0) held.Add(control);
            else if (!held[lever].IsEngaged) held[lever] = control;
        }
        return held;
    }

    private IEnumerable<Drawstop> TuttiDrawstops()
    {
        for (int mi = 0; mi < Manuals.Count; mi++)
        {
            for (int i = 0; i < Manuals[mi].Stops.Count; i++)
                if (_odf.Manuals[mi].Stops[i].NoiseKind == Ripieno.Core.Models.Go.GoNoiseKind.None)
                    yield return Manuals[mi].Stops[i];
            foreach (var c in Manuals[mi].Couplers)
                if (!c.UnisonOff) yield return c;
        }
    }

    public bool CanUndo => _history.CanUndo;
    public bool CanRedo => _history.CanRedo;

    /// <summary>Puts back the registration before the last recall, General Cancel or crescendo move.</summary>
    public void Undo()
    {
        if (_history.Undo()) SetterChanged?.Invoke();
    }

    public void Redo()
    {
        if (_history.Redo()) SetterChanged?.Invoke();
    }

    /// <summary>
    /// GOCombination::Push: recalls the combination (undoable), or stores into it while Set is on.
    /// </summary>
    internal void Push(Combination c)
    {
        if (SetMode)
        {
            // 8 Nov 2026, user: Set then 1, 2, 3 stored the same stops in all three. As on a real organ, Set serves one memory:
            // after a store it goes off (a refused store, locked memories, leaves it as it is)
            if (Store(c)) SetMode = false;
            return;
        }
        _history.Track(() => { c.Recall(); _history.LastPushed = c; });
        SetterChanged?.Invoke();
    }

    /// <summary>A crescendo step: one undo step for the whole sweep; in override mode the piston lights go off.</summary>
    internal void PushCrescendo(Combination c, int layer)
    {
        if (SetMode)
        {
            Store(c);
            return;
        }
        _history.Track(() =>
        {
            c.Recall(layer);
            if (layer == DrawstopLayers.None) _history.LastPushed = null;
        }, coalesce: true);
        SetterChanged?.Invoke();
    }

    /// <summary>Stores the registration into a memory with the current setter type and Full; false when locked or protected.</summary>
    internal bool Store(Combination c)
    {
        if (CombinationsLocked || !_combinations.Store(c, SetterType, StoreInvisible)) return false;
        CombinationStored?.Invoke();
        return true;
    }

    /// <summary>Insert/Delete moved memories around, or a crescendo mode changed: time to save.</summary>
    internal void NotifyMemoryChanged() => CombinationStored?.Invoke();

    /// <summary>A setter divisional button (manual index 0-based, number 1-based): recalls the manual's registration, or stores it while Set is on.</summary>
    public void RecallSetterDivisional(int manualIndex, int number)
    {
        if (_combinations.SetterDivisional(manualIndex, number) is { } c) Push(c);
    }

    public bool IsSetterDivisionalLit(int manualIndex, int number) =>
        _combinations.SetterDivisional(manualIndex, number) is { } c && IsLastPushed(c);

    public bool SetterDivisionalExists(int manualIndex, int number) => _combinations.SetterDivisional(manualIndex, number) != null;

    internal bool IsLastPushed(Combination c) => ReferenceEquals(_history.LastPushed, c);

    /// <summary>The ODF general was the last combination recalled: its piston is lit (GO lights it).</summary>
    public bool IsGeneralLit(int number) => _combinations.General(number) is { } c && IsLastPushed(c);

    public bool IsDivisionalLit(int manualIndex, int number) => _combinations.Divisional(manualIndex, number) is { } c && IsLastPushed(c);

    internal CombinationMemory Memory => _combinations;
}
