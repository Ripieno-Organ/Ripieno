namespace Ripieno.Player.Engine.Model;

/// <summary>
/// GrandOrgue's crescendo (GOSetter crescendos): 4 banks A..D of 32 steps, each a general memory.
/// <see cref="Step"/> 0 is "crescendo closed"; moving up pushes every step on the way.
/// In override mode a step replaces the registration; in add mode (OverrideMode off) its drawstops
/// are laid over the organist's registration and go away when the crescendo comes back,
/// as GO's "crescendo-A" combination states do. Steps are stored with Set + Next/Previous/Current.
/// </summary>
public sealed class CrescendoControl
{
    public const int Banks = CombinationMemory.CrescendoBanks;
    public const int Steps = CombinationMemory.CrescendoSteps;

    private readonly OrganController _organ;
    private readonly CombinationMemory _memory;

    internal CrescendoControl(OrganController organ, CombinationMemory memory)
    {
        _organ = organ;
        _memory = memory;
    }

    /// <summary>The crescendo in use, 0..3 (GO "CrescendoA".."CrescendoD").</summary>
    public int Bank { get; private set; }

    public string BankLetter => ((char)('A' + Bank)).ToString();

    /// <summary>0 = closed, 1..32 = the step reached.</summary>
    public int Step { get; private set; }

    /// <summary>Step, bank, mode or memory changed.</summary>
    public event Action? Changed;

    /// <summary>
    /// GO "CrescendoOverride" of the current bank: on (GO's default) a step replaces the
    /// registration, off it is added to what the organist drew.
    /// </summary>
    public bool OverrideMode
    {
        get => _memory.CrescendoOverride[Bank];
        set
        {
            if (_memory.CrescendoOverride[Bank] == value) return;
            // What add mode laid over the registration would otherwise stay stuck
            if (value) ClearLayer();
            _memory.CrescendoOverride[Bank] = value;
            _organ.NotifyMemoryChanged();
            Changed?.Invoke();
        }
    }

    /// <summary>GO "CrescendoA".."D": the other crescendo takes over at the same step.</summary>
    public void SetBank(int bank)
    {
        bank = Math.Clamp(bank, 0, Banks - 1);
        if (bank == Bank) return;
        if (!OverrideMode) ClearLayer();
        Bank = bank;
        if (Step > 0 && !_organ.SetMode) PushStep(Step);
        Changed?.Invoke();
    }

    /// <summary>The crescendo pedal: 0..32. Ignored while Set is on, as in GO.</summary>
    public void SetStep(int step) => MoveTo(step, force: false);

    /// <summary>
    /// The crescendo slider of the registration bar (6 Dec 2026: with Set on it did nothing, so a crescendo could never be
    /// filled from the bar): without Set it moves as the pedal; with Set on it stores the registration into the step it is
    /// moved to, only that one, and Set goes off, as with a memory button.
    /// </summary>
    public void SetStepByHand(int step)
    {
        step = Math.Clamp(step, 0, Steps);
        if (!_organ.SetMode) { SetStep(step); return; }
        if (step == 0 || !Store(step)) return;
        Step = step;
        _organ.SetMode = false;
        Changed?.Invoke();
    }

    /// <summary>A MIDI expression value 0..127 mapped onto the 33 positions.</summary>
    public void SetFromPedal(int value) => SetStep(Math.Clamp(value, 0, 127) * (Steps + 1) / 128);

    /// <summary>GO "CrescendoNext": one step up, stored into in Set mode.</summary>
    public void Next() => MoveTo(Step + 1, force: true);

    /// <summary>GO "CrescendoPrev".</summary>
    public void Previous() => MoveTo(Step - 1, force: true);

    /// <summary>GO "CrescendoCurrent": pushes the current step again (stores into it in Set mode).</summary>
    public void Current()
    {
        if (Step == 0) return;
        PushStep(Step);
        Changed?.Invoke();
    }

    /// <summary>Stores the registration into a step of the current bank whatever Set says (refused when locked).</summary>
    public bool Store(int step)
    {
        if (step < 1 || step > Steps || !_organ.Store(Memory(step))) return false;
        Changed?.Invoke();
        return true;
    }

    public bool IsEmpty(int step) => step < 1 || step > Steps || Memory(step).IsEmpty;

    /// <summary>
    /// A ready-made crescendo into the current bank, only when none of its steps holds anything (the caller saves):
    /// <paramref name="rungs"/>, each the stops drawn so far, spread over the 32 steps with the last rung on the last step.
    /// It is laid over the organist's registration and goes away when the crescendo closes (add mode): a crescendo made
    /// by Ripieno must never take away what the organist drew.
    /// </summary>
    internal bool FillIfEmpty(IReadOnlyList<IReadOnlyCollection<Drawstop>> rungs)
    {
        if (rungs.Count == 0) return false;
        for (int step = 1; step <= Steps; step++)
            if (!Memory(step).IsEmpty) return false;
        for (int step = 1; step <= Steps; step++)
            Memory(step).SetSpeaking(rungs[(step * rungs.Count + Steps - 1) / Steps - 1]);
        _memory.CrescendoOverride[Bank] = false;
        Changed?.Invoke();
        return true;
    }

    private void MoveTo(int target, bool force)
    {
        target = Math.Clamp(target, 0, Steps);
        if ((_organ.SetMode && !force) || target == Step) return;
        // GOSetter::Crescendo pushes every step on the way
        while (Step < target) PushStep(++Step);
        while (Step > target)
        {
            if (--Step > 0) PushStep(Step);
            else if (!OverrideMode) ClearLayer();
        }
        Changed?.Invoke();
    }

    private void PushStep(int step) =>
        _organ.PushCrescendo(Memory(step), OverrideMode ? DrawstopLayers.None : DrawstopLayers.Crescendo(Bank));

    private void ClearLayer()
    {
        int layer = DrawstopLayers.Crescendo(Bank);
        foreach (var e in _memory.CrescendoMemories[0].Template) e.Control.SetLayer(layer, false);
    }

    private Combination Memory(int step) => _memory.CrescendoMemories[Bank * Steps + step - 1];
}
