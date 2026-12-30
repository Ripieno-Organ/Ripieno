namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// Whether the wind's pitch is held still because this PC does not keep up: the one owner of that rule (27 Dec 2026,
/// user: «se il PC non regge, freni tirati come il mio portatile, si abilita questa opzione»). Held, the wind goes on
/// making the pipes softer under load but no longer flatter (wind.rs, <c>WindSet::still</c>), and a pipe whose pitch does
/// not move copies its sample instead of working every frame out: several times cheaper.
/// Once held it stays held while the organ is loaded: a pitch that comes and goes by some cents would be heard more
/// than a wind that stands still. A single late block is a hiccup of the system and holds nothing.
/// A block in which the governor took voices for lack of time counts as a late one (29 Dec 2026): it was in time only
/// because tails were cut, and with the pitch held those voices cost a fraction and stay. Until then the voices went at
/// level 1 and the wind was held at level 2: on Giubiasco thousands of tails were taken with the wind still moving.
/// </summary>
public sealed class WindHold
{
    /// <summary>Blocks late for their load (not for a pause of the system) within <see cref="WithinSeconds"/> that hold the pitch.</summary>
    public const int LateBlocks = 3;
    public const double WithinSeconds = 30;

    /// <summary>The governor's level from which the quality is lowered in a way that can be heard (AudioLoadLog.Heard): held before that goes on.</summary>
    public const int HeardLevel = 2;

    private readonly double[] _late = new double[LateBlocks];
    private int _count;
    private double _now;
    private volatile bool _held;

    public bool Held => _held;

    /// <summary>
    /// After every block: how long it lasts, whether it was late for the voices it had (a pause of the system or a
    /// collection of memory is not the PC failing to keep up), the governor's level, and whether the governor took
    /// voices in it because there was no time for them.
    /// </summary>
    public void Block(double seconds, bool lateForItsLoad, int level, bool tookVoices = false)
    {
        _now += seconds;
        if (_held) return;
        if (level >= HeardLevel) { _held = true; return; }
        if (!lateForItsLoad && !tookVoices) return;
        _late[_count % LateBlocks] = _now;
        _count++;
        // The oldest of the last three is still inside the window: three in half a minute
        if (_count >= LateBlocks && _now - _late[_count % LateBlocks] <= WithinSeconds) _held = true;
    }

    /// <summary>Another organ: it starts with its wind whole.</summary>
    public void Reset()
    {
        _held = false;
        _count = 0;
    }
}
