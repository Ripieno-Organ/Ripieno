namespace Ripieno.Player.Controls;

/// <summary>
/// The position a score draws while music plays: the ONE owner of the smooth glide, used by the «Partitura» view
/// (<see cref="ScoreView"/>) and the canto editor's score (<see cref="CantoScore"/>).
/// The player advances in steps of the Windows timer (about 15 ms) while frames come every 16.7 ms, so a score drawn at
/// the player's position moves two steps, then none (7 Nov 2026, user: «si muove a scatti»; 5 Dec 2026 the same in Canti).
/// This clock runs on from frame to frame at the player's speed and only leans towards the player's position.
/// </summary>
public sealed class PlayGlide
{
    private double _lastActual = double.NaN, _actualChangedAt;

    /// <summary>The position to draw, in the seconds of <see cref="Source"/>.</summary>
    public double Position { get; private set; }

    /// <summary>What the position belongs to (the song playing); a different source starts again from its position.</summary>
    public object? Source { get; private set; }

    /// <summary>
    /// A frame at <paramref name="now"/> seconds, <paramref name="dt"/> after the last one: the player of
    /// <paramref name="source"/> is at <paramref name="actual"/> and runs at <paramref name="speed"/>. Returns <see cref="Position"/>.
    /// </summary>
    public double Follow(double now, double dt, double actual, double speed, object? source)
    {
        if (actual != _lastActual) { _lastActual = actual; _actualChangedAt = now; }
        // Moving = the position advances, whoever plays it
        bool moving = now - _actualChangedAt < 0.08;
        if (!ReferenceEquals(source, Source) || !moving || Math.Abs(actual - Position) > 0.3) Position = actual;
        else
        {
            double p = Position + dt * speed;
            p += (actual - p) * (1 - Math.Exp(-dt * 7));   // drift back to the music, gently, the same at any frame rate
            Position = Math.Min(p, actual + 0.04);         // never far ahead of what sounds
        }
        Source = source;
        return Position;
    }

    /// <summary>Takes a position as it is, without gliding (a clock that is already smooth, e.g. the read-along one).</summary>
    public void Set(double position, object? source)
    {
        Position = position;
        Source = source;
    }
}
