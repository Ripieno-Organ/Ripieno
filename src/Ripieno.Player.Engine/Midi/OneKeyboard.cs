namespace Ripieno.Player.Engine.Midi;

/// <summary>What the right hand does on the one keyboard.</summary>
public enum RightHand
{
    /// <summary>It plays the same manual as the left.</summary>
    Together,
    /// <summary>Its highest key also plays another manual: the melody stands out.</summary>
    Melody,
    /// <summary>It plays another manual instead: the keyboard is split in two.</summary>
    Split,
}

/// <summary>
/// «Una tastiera sola» (25 Dec 2026, user: «ok fallo», a button on the console, off until the organist turns it on):
/// who has one keyboard and no pedalboard plays the whole organ. The choice of the organist for one organ, and the one
/// owner of which manuals it means there (<see cref="Keyboards"/>) and of what the native router is told
/// (<see cref="On"/>; midi.rs plays it). Only the keys played on the keyboard are helped, never a piece Ripieno plays.
/// </summary>
public sealed record OneKeyboard
{
    /// <summary>Middle C: the hands part there until the organist moves the point.</summary>
    public const int DefaultPoint = 60;

    /// <summary>The point stays inside the keys a keyboard of 61 has, one octave from each end.</summary>
    public const int LowestPoint = 48, HighestPoint = 84;

    /// <summary>The lowest key of the left hand also plays the feet, and stays until the next one or until every key is up.</summary>
    public bool Bass { get; init; }

    public RightHand Right { get; init; }

    /// <summary>The first key of the right hand (MIDI note of the key, before the transposer).</summary>
    public int Point { get; init; } = DefaultPoint;

    /// <summary>The manuals the helps mean on an organ (places among its manuals, -1 = it has none).</summary>
    /// <param name="Hands">The manual the keyboard plays.</param>
    /// <param name="Feet">The pedalboard.</param>
    /// <param name="Other">The manual above <paramref name="Hands"/>, for the melody or the right hand.</param>
    public readonly record struct Manuals(int Hands, int Feet, int Other);

    /// <summary>
    /// The hands play the lowest manual of the console that listens to a keyboard (the lowest one when none does), the
    /// other manual is the next one up, the feet the pedalboard. <paramref name="console"/>: the console's keyboards,
    /// lowest first, the pedalboard (manual 0 of an organ that has one) among them.
    /// </summary>
    public static Manuals Keyboards(IReadOnlyList<MidiBinding> bindings, IReadOnlyList<int> console, bool hasPedals)
    {
        int feet = hasPedals && console.Contains(0) ? 0 : -1;
        var manuals = console.Where(m => m != feet).ToList();
        int at = manuals.FindIndex(m => m < bindings.Count && bindings[m].IsSet);
        if (at < 0) at = manuals.Count > 0 ? 0 : -1;
        return new Manuals(at >= 0 ? manuals[at] : -1, feet, at >= 0 && at + 1 < manuals.Count ? manuals[at + 1] : -1);
    }

    /// <summary>What of this choice the organ can do: a help that needs a manual the organ has not is off.</summary>
    public MidiHelps On(Manuals manuals)
    {
        bool bass = Bass && manuals.Hands >= 0 && manuals.Feet >= 0;
        bool melody = Right == RightHand.Melody && manuals.Hands >= 0 && manuals.Other >= 0;
        bool split = Right == RightHand.Split && manuals.Hands >= 0 && manuals.Other >= 0;
        if (!bass && !melody && !split) return MidiHelps.None;
        return new MidiHelps
        {
            From = manuals.Hands, Point = Math.Clamp(Point, LowestPoint, HighestPoint),
            BassTo = bass ? manuals.Feet : -1, MelodyTo = melody ? manuals.Other : -1, Upper = split ? manuals.Other : -1,
        };
    }
}
