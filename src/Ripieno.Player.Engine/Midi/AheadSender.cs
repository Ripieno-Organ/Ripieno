using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Engine.Midi;

/// <summary>
/// Sends a piece to the engine a little ahead, every note with the frame it is due at (27 Dec 2026, the phone: its card asks
/// for blocks of 20 ms and more, and notes written equal came out one short and one long). The clock is the engine's own: a
/// card that stops makes the piece wait, a thread that wakes less than <see cref="AheadSeconds"/> late moves nothing.
/// </summary>
public sealed class AheadSender(SoundEngine engine, MidiSongPlayer player, IMidiSongTarget target)
{
    /// <summary>More than the card takes in one go and than a garbage collection stops the sender.</summary>
    public const double AheadSeconds = 0.1;

    /// <summary>The step the piece is walked in: how exactly a note's time is known.</summary>
    private const double Step = 0.001;

    private readonly long _start = engine.FramesRendered;
    private double _sent;

    /// <summary>Sends what falls due up to now; false once the piece is over. Called every few ms, with the organ locked.</summary>
    public bool Pump()
    {
        double now = (engine.FramesRendered - _start) / (double)engine.SampleRate;
        bool more = true;
        while (more && _sent < now)
        {
            _sent += Step;
            engine.KeysDue(_start + (long)((_sent + AheadSeconds) * engine.SampleRate));
            more = player.Pump(_sent, target);
        }
        engine.KeysDue(0);
        return more;
    }
}
