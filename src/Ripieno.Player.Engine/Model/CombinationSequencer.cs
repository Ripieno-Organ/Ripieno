using System.Globalization;

namespace Ripieno.Player.Engine.Model;

/// <summary>
/// GrandOrgue's sequencer (GOSetter frame generals): 1000 general memories, positions 0..999.
/// Moving with Next/Previous/a digit recalls the new position, or stores into it while
/// <see cref="OrganController.SetMode"/> is on; Home and the -1/+10.. steps only move.
/// </summary>
public sealed class CombinationSequencer
{
    public const int Count = CombinationMemory.FrameCount;

    private readonly OrganController _organ;
    private readonly Combination[] _frames;
    // GOSetter m_NumericModeDigitsEntered / m_NumericModeAccomulated: -1 = not entering a number
    private int _digitsEntered = -1;
    private int _number;

    internal CombinationSequencer(OrganController organ, Combination[] frames)
    {
        _organ = organ;
        _frames = frames;
    }

    /// <summary>The current frame, 0..999.</summary>
    public int Position { get; private set; }

    /// <summary>The hundreds of the position, 0..9 (GO shows it in the "Current" display).</summary>
    public int Bank => Position / 100;

    /// <summary>What GO's sequencer label shows: "042", or "4__" while a number is being typed after N.</summary>
    public string DisplayText => _digitsEntered < 0
        ? Position.ToString("D3", CultureInfo.InvariantCulture)
        : (_digitsEntered == 0 ? "" : _number.ToString("D" + _digitsEntered, CultureInfo.InvariantCulture)) + new string('_', 3 - _digitsEntered);

    /// <summary>The N button is waiting for three digits.</summary>
    public bool IsEnteringNumber => _digitsEntered >= 0;

    /// <summary>Position, display or memory changed.</summary>
    public event Action? Changed;

    public bool IsEmpty(int position) => (uint)position >= Count || _frames[position].IsEmpty;

    /// <summary>GO "Next": one position on, recalled (stored in Set mode).</summary>
    public void Next() => MoveTo(Position + 1, push: true);

    /// <summary>GO "Prev".</summary>
    public void Previous() => MoveTo(Position - 1, push: true);

    /// <summary>GO "Current": recalls the current position again (stores into it in Set mode).</summary>
    public void Current() => MoveTo(Position, push: true);

    /// <summary>GO "Home" (000): back to position 0 without recalling it.</summary>
    public void Home() => MoveTo(0, push: false);

    /// <summary>GO "-1".."+100": moves without recalling; wraps round 0..999.</summary>
    public void Move(int delta) => MoveTo(Position + delta, push: false);

    /// <summary>Goes to a position and recalls it, or stores into it in Set mode (GOSetter::SetPosition).</summary>
    public void Recall(int position) => MoveTo(position, push: true);

    /// <summary>
    /// GO "L0".."L9": the last digit of the position, recalled. After N, three digits make the
    /// position (GOSetter numeric mode).
    /// </summary>
    public void Digit(int digit)
    {
        digit = Math.Clamp(digit, 0, 9);
        if (_digitsEntered < 0)
        {
            MoveTo(Position - Position % 10 + digit, push: true);
            return;
        }
        _digitsEntered++;
        _number = _number * 10 + digit;
        if (_digitsEntered < 3)
        {
            Changed?.Invoke();
            return;
        }
        _digitsEntered = -1;
        MoveTo(_number, push: true);
    }

    /// <summary>
    /// Enter while typing a number: goes to the digits typed so far ("12" is position 12), or stays
    /// where it is when none were typed. Not in GO (its keys are mouse buttons), added for the keyboard.
    /// </summary>
    public void ConfirmNumber()
    {
        if (_digitsEntered < 0) return;
        int typed = _digitsEntered, number = _number;
        _digitsEntered = -1;
        if (typed == 0) Changed?.Invoke();
        else MoveTo(number, push: true);
    }

    /// <summary>GO "N": starts typing a three-digit position, or cancels it.</summary>
    public void ToggleNumberEntry()
    {
        _digitsEntered = _digitsEntered < 0 ? 0 : -1;
        _number = 0;
        Changed?.Invoke();
    }

    /// <summary>Stores the registration into the current position whatever Set says (refused when memories are locked).</summary>
    public bool Store()
    {
        if (!_organ.Store(_frames[Position])) return false;
        Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// GO "Insert": the frames from the current position on move one up (the last is lost), then
    /// the current position is pushed: in Set mode it takes the registration, otherwise it recalls
    /// the copy it now holds.
    /// </summary>
    public void Insert()
    {
        if (_organ.CombinationsLocked) return;
        bool changed = false;
        for (int j = Count - 1; j > Position; j--) changed |= Copy(j - 1, j);
        MoveTo(Position, push: true);
        if (changed) _organ.NotifyMemoryChanged();
    }

    /// <summary>GO "Delete": the frames after the current position move one down; the last keeps its content.</summary>
    public void Delete()
    {
        if (_organ.CombinationsLocked) return;
        bool changed = false;
        for (int j = Position; j < Count - 1; j++) changed |= Copy(j + 1, j);
        Changed?.Invoke();
        if (changed) _organ.NotifyMemoryChanged();
    }

    private bool Copy(int from, int to)
    {
        bool changed = !_frames[from].IsEmpty || !_frames[to].IsEmpty;
        _frames[to].CopyFrom(_frames[from]);
        return changed;
    }

    private void MoveTo(int position, bool push)
    {
        Position = ((position % Count) + Count) % Count;
        if (push) _organ.Push(_frames[Position]);
        Changed?.Invoke();
    }
}
