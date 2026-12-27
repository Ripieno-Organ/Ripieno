namespace Ripieno.Player.Engine.Model;

/// <summary>
/// GrandOrgue's banked generals (GOSetter "General01".."General50" + "GeneralPrev"/"GeneralNext"):
/// 50 generals per bank, 20 banks A..T, all independent of the ODF's generals.
/// </summary>
public sealed class SetterGenerals
{
    public const int Banks = CombinationMemory.SetterGeneralBanks;
    public const int PerBank = CombinationMemory.SetterGeneralsPerBank;

    private readonly OrganController _organ;
    private readonly Combination[] _generals;

    internal SetterGenerals(OrganController organ, Combination[] generals)
    {
        _organ = organ;
        _generals = generals;
    }

    /// <summary>The current bank, 0..19.</summary>
    public int Bank { get; private set; }

    /// <summary>The bank as GO shows it: A..T.</summary>
    public string BankLetter => ((char)('A' + Bank)).ToString();

    /// <summary>Bank, light or memory changed.</summary>
    public event Action? Changed;

    /// <summary>GO "GeneralPrev": stops at A.</summary>
    public void PreviousBank() => SetBank(Bank - 1);

    /// <summary>GO "GeneralNext": stops at T.</summary>
    public void NextBank() => SetBank(Bank + 1);

    public void SetBank(int bank)
    {
        bank = Math.Clamp(bank, 0, Banks - 1);
        if (bank == Bank) return;
        Bank = bank;
        Changed?.Invoke();
    }

    /// <summary>A general piston of the current bank (1..50): recalls it, or stores into it in Set mode.</summary>
    public void Push(int number)
    {
        if (Get(number) is not { } c) return;
        _organ.Push(c);
        Changed?.Invoke();
    }

    /// <summary>Stores the registration into a general of the current bank whatever Set says (refused when locked).</summary>
    public bool Store(int number)
    {
        if (Get(number) is not { } c || !_organ.Store(c)) return false;
        Changed?.Invoke();
        return true;
    }

    public bool IsEmpty(int number) => Get(number)?.IsEmpty ?? true;

    /// <summary>Whether a general can draw <paramref name="stop"/> in a ready-made registration (<see cref="Combination.CanDraw"/>).</summary>
    internal bool CanDraw(Drawstop stop) => _generals.Length > 0 && _generals[0].CanDraw(stop);

    /// <summary>A ready-made registration into a general of the current bank, only when it holds nothing (the caller saves).</summary>
    internal bool FillIfEmpty(int number, IReadOnlyCollection<Drawstop> drawn)
    {
        if (Get(number) is not { IsEmpty: true } c) return false;
        c.SetSpeaking(drawn);
        Changed?.Invoke();
        return true;
    }

    /// <summary>The general of the current bank was the last combination pushed: its button is lit.</summary>
    public bool IsLit(int number) => Get(number) is { } c && _organ.IsLastPushed(c);

    private Combination? Get(int number) =>
        number >= 1 && number <= PerBank ? _generals[Bank * PerBank + number - 1] : null;
}
